using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using BetterBTD.Services.Updates;
using OpenCvSharp;

namespace BetterBTD.Services.Diagnostics;

public sealed partial class TencentClsErrorLogUploadService : IErrorLogUploadService
{
    internal const string RegionMetadataKey = "BetterBTD.ClsRegion";
    internal const string TopicIdMetadataKey = "BetterBTD.ClsTopicId";
    private const string DebugEnableEnvVar = "BETTERBTD_CLS_ENABLE_IN_DEBUG";
    private const int FallbackDownscaleWidth = 1280;
    private const int FallbackDownscaleHeight = 720;

    private static readonly Lazy<TencentClsErrorLogUploadService> InstanceHolder =
        new(() => new TencentClsErrorLogUploadService());

    private static readonly int[] PrimaryEncodeQualities = [75, 60, 45];
    private static readonly int[] FallbackEncodeQualities = [65, 50];

    private readonly ErrorLogUploadOptions _options;
    private readonly Func<bool> _isRuntimeLoggingEnabled;
    private readonly Func<bool> _isErrorLogUploadEnabled;
    private readonly Func<string> _appVersionProvider;
    private readonly Func<string> _uiLanguageProvider;
    private readonly Func<string> _captureModeProvider;
    private readonly HttpClient _httpClient;
    private readonly TimeProvider _timeProvider;
    private readonly object _quotaSyncRoot = new();
    private readonly Dictionary<string, DateTimeOffset> _fingerprintLastSentAt = new(StringComparer.Ordinal);
    private readonly Queue<DateTimeOffset> _recentUploadTimestamps = new();
    private readonly ConcurrentDictionary<int, Task> _inFlightTasks = new();

    private int _nextTaskId;
    private volatile bool _isTestApiMode;

    private TencentClsErrorLogUploadService()
        : this(
            LoadDefaultOptions(),
            () => ConfigurationService.Instance.Current.RuntimeLoggingEnabled,
            () => ConfigurationService.Instance.Current.ErrorLogUploadEnabled,
            () => ApplicationUpdateService.Instance.CurrentVersion,
            () => ConfigurationService.Instance.Current.LanguageCode,
            () => ConfigurationService.Instance.Current.CaptureModeName,
            Helpers.Http.HttpClientFactory.GetClient("tencent-cls-error-upload", static () => new HttpClient()),
            TimeProvider.System)
    {
    }

    internal TencentClsErrorLogUploadService(
        ErrorLogUploadOptions options,
        Func<bool> isRuntimeLoggingEnabled,
        Func<bool> isErrorLogUploadEnabled,
        Func<string>? appVersionProvider = null,
        Func<string>? uiLanguageProvider = null,
        Func<string>? captureModeProvider = null,
        HttpClient? httpClient = null,
        TimeProvider? timeProvider = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _isRuntimeLoggingEnabled = isRuntimeLoggingEnabled ?? throw new ArgumentNullException(nameof(isRuntimeLoggingEnabled));
        _isErrorLogUploadEnabled = isErrorLogUploadEnabled ?? throw new ArgumentNullException(nameof(isErrorLogUploadEnabled));
        _appVersionProvider = appVersionProvider ?? (() => "0.0.0-test");
        _uiLanguageProvider = uiLanguageProvider ?? (() => string.Empty);
        _captureModeProvider = captureModeProvider ?? (() => string.Empty);
        _httpClient = httpClient ?? new HttpClient();
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public static TencentClsErrorLogUploadService Instance => InstanceHolder.Value;

    public void SetTestApiMode(bool enabled)
    {
        _isTestApiMode = enabled;
    }

    public void QueueUpload(ErrorLogUploadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!ShouldAttemptUpload())
        {
            return;
        }

        var taskId = Interlocked.Increment(ref _nextTaskId);
        var uploadTask = Task.Run(async () =>
        {
            try
            {
                await UploadAsync(request, CancellationToken.None).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"CLS background error upload failed: {ex.Message}");
            }
        });

        _inFlightTasks[taskId] = uploadTask;
        _ = uploadTask.ContinueWith(
            _ => _inFlightTasks.TryRemove(taskId, out var _),
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    public async Task<bool> UploadAsync(ErrorLogUploadRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!ShouldAttemptUpload())
        {
            return false;
        }

        var fingerprint = NormalizeFingerprint(request);
        if (!TryReserveQuota(fingerprint))
        {
            return false;
        }

        try
        {
            var payloadJson = BuildClsRequestJson(request, fingerprint);
            var endpoint = BuildTrackLogEndpoint(_options.Region, _options.TopicId);

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(_options.RequestTimeout);

            using var httpRequest = new HttpRequestMessage(HttpMethod.Post, endpoint)
            {
                Content = new StringContent(payloadJson, Encoding.UTF8, "application/json")
            };

            using var response = await _httpClient.SendAsync(httpRequest, timeoutCts.Token).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var responseBody = await SafeReadResponseAsync(response, timeoutCts.Token).ConfigureAwait(false);
                Debug.WriteLine($"CLS error upload rejected with HTTP {(int)response.StatusCode}: {responseBody}");
                return false;
            }

            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException or IOException or UnauthorizedAccessException or OpenCVException)
        {
            Debug.WriteLine($"CLS error upload failed: {ex.Message}");
            return false;
        }
    }

    public async Task FlushAsync(TimeSpan timeout)
    {
        var pending = _inFlightTasks.Values.ToArray();
        if (pending.Length == 0)
        {
            return;
        }

        var effectiveTimeout = timeout <= TimeSpan.Zero ? TimeSpan.FromMilliseconds(100) : timeout;
        try
        {
            var allTasks = Task.WhenAll(pending);
            var completed = await Task.WhenAny(allTasks, Task.Delay(effectiveTimeout)).ConfigureAwait(false);
            if (completed == allTasks)
            {
                await allTasks.ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"CLS error upload flush ended with exception: {ex.Message}");
        }
    }

    internal static string BuildTrackLogEndpoint(string region, string topicId)
    {
        var normalizedRegion = region.Trim();
        var normalizedTopicId = Uri.EscapeDataString(topicId.Trim());
        return $"https://{normalizedRegion}.cls.tencentcs.com/tracklog?topic_id={normalizedTopicId}";
    }

    internal static string SanitizeAndTruncateText(string? text, int maxChars)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var sanitized = SanitizeText(text);
        if (maxChars <= 0 || sanitized.Length <= maxChars)
        {
            return sanitized;
        }

        const string marker = "\n...[truncated]...\n";
        if (maxChars <= marker.Length + 2)
        {
            return sanitized[..maxChars];
        }

        var remaining = maxChars - marker.Length;
        var headLength = (int)(remaining * 0.65);
        var tailLength = remaining - headLength;
        return string.Concat(
            sanitized.AsSpan(0, headLength),
            marker,
            sanitized.AsSpan(sanitized.Length - tailLength, tailLength));
    }

    internal static string SanitizeText(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        var result = WindowsBackslashUserPathRegex().Replace(text, "$1<user>");
        result = WindowsForwardSlashUserPathRegex().Replace(result, "$1<user>");
        return result;
    }

    internal static EncodedObservationImage? TryEncodeObservationImage(
        string? imagePath,
        int maxWidth,
        int maxHeight,
        int maxBase64Chars)
    {
        if (string.IsNullOrWhiteSpace(imagePath) || !File.Exists(imagePath))
        {
            return null;
        }

        try
        {
            using var original = Cv2.ImRead(imagePath, ImreadModes.Color);
            if (original.Empty())
            {
                return null;
            }

            using var bounded = ResizeToFit(original, maxWidth, maxHeight);
            if (TryEncodeMatWithinLimit(bounded, PrimaryEncodeQualities, maxBase64Chars, out var encoded))
            {
                return encoded;
            }

            var fallbackWidth = Math.Min(maxWidth, FallbackDownscaleWidth);
            var fallbackHeight = Math.Min(maxHeight, FallbackDownscaleHeight);
            if (bounded.Width > fallbackWidth || bounded.Height > fallbackHeight)
            {
                using var downscaled = ResizeToFit(bounded, fallbackWidth, fallbackHeight);
                if (TryEncodeMatWithinLimit(downscaled, FallbackEncodeQualities, maxBase64Chars, out encoded))
                {
                    return encoded;
                }
            }

            return EncodedObservationImage.OmittedTooLarge(bounded.Width, bounded.Height);
        }
        catch (Exception ex) when (ex is OpenCVException or IOException or UnauthorizedAccessException)
        {
            Debug.WriteLine($"Failed to encode observation image '{imagePath}': {ex.Message}");
            return null;
        }
    }

    private bool ShouldAttemptUpload()
    {
        return _options.EnabledInCurrentBuild &&
            !_isTestApiMode &&
            !string.IsNullOrWhiteSpace(_options.Region) &&
            !string.IsNullOrWhiteSpace(_options.TopicId) &&
            _isRuntimeLoggingEnabled() &&
            _isErrorLogUploadEnabled();
    }

    private bool TryReserveQuota(string fingerprint)
    {
        var now = _timeProvider.GetUtcNow();
        lock (_quotaSyncRoot)
        {
            if (_options.FingerprintCooldown > TimeSpan.Zero &&
                _fingerprintLastSentAt.TryGetValue(fingerprint, out var lastSentAt) &&
                now - lastSentAt < _options.FingerprintCooldown)
            {
                return false;
            }

            var dayCutoff = now - TimeSpan.FromDays(1);
            while (_recentUploadTimestamps.Count > 0 && _recentUploadTimestamps.Peek() <= dayCutoff)
            {
                _recentUploadTimestamps.Dequeue();
            }

            if (_options.MaxUploadsPerDay > 0 && _recentUploadTimestamps.Count >= _options.MaxUploadsPerDay)
            {
                return false;
            }

            var hourCutoff = now - TimeSpan.FromHours(1);
            var uploadsInLastHour = 0;
            foreach (var timestamp in _recentUploadTimestamps)
            {
                if (timestamp > hourCutoff)
                {
                    uploadsInLastHour++;
                }
            }

            if (_options.MaxUploadsPerHour > 0 && uploadsInLastHour >= _options.MaxUploadsPerHour)
            {
                return false;
            }

            _fingerprintLastSentAt[fingerprint] = now;
            _recentUploadTimestamps.Enqueue(now);

            if (_fingerprintLastSentAt.Count > 256)
            {
                var expiredKeys = _fingerprintLastSentAt
                    .Where(pair => now - pair.Value >= _options.FingerprintCooldown)
                    .Select(pair => pair.Key)
                    .ToArray();
                foreach (var key in expiredKeys)
                {
                    _fingerprintLastSentAt.Remove(key);
                }
            }

            return true;
        }
    }

    private string BuildClsRequestJson(ErrorLogUploadRequest request, string fingerprint)
    {
        var occurredAtUtc = request.OccurredAt.ToUniversalTime();
        var contents = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["app_version"] = SafeField(_appVersionProvider()),
            ["error_source"] = ToSourceKey(request.Source),
            ["occurred_at_utc"] = occurredAtUtc.ToString("O", CultureInfo.InvariantCulture),
            ["fingerprint"] = fingerprint,
            ["log_text"] = SanitizeAndTruncateText(request.LogText, _options.MaxLogTextChars)
        };

        AddIfNotEmpty(contents, "message", SanitizeAndTruncateText(request.Message, 2048));
        AddIfNotEmpty(contents, "ui_language", _uiLanguageProvider());
        AddIfNotEmpty(contents, "capture_mode", _captureModeProvider());

        if (request.Metadata is not null)
        {
            foreach (var (key, value) in request.Metadata)
            {
                if (string.IsNullOrWhiteSpace(key) || string.IsNullOrWhiteSpace(value))
                {
                    continue;
                }

                var normalizedKey = key.Trim();
                if (!contents.ContainsKey(normalizedKey))
                {
                    contents[normalizedKey] = SanitizeAndTruncateText(value.Trim(), 2048);
                }
            }
        }

        if (!string.IsNullOrWhiteSpace(request.ObservationImagePath))
        {
            var encodedImage = TryEncodeObservationImage(
                request.ObservationImagePath,
                _options.MaxImageWidth,
                _options.MaxImageHeight,
                _options.MaxImageBase64Chars);

            if (encodedImage is { Base64: not null })
            {
                contents["observation_mime"] = encodedImage.MimeType;
                contents["observation_width"] = encodedImage.Width.ToString(CultureInfo.InvariantCulture);
                contents["observation_height"] = encodedImage.Height.ToString(CultureInfo.InvariantCulture);
                contents["observation_bytes"] = encodedImage.ByteLength.ToString(CultureInfo.InvariantCulture);
                contents["observation_base64"] = encodedImage.Base64;
            }
            else if (encodedImage is { Status: not null })
            {
                contents["observation_status"] = encodedImage.Status;
                contents["observation_width"] = encodedImage.Width.ToString(CultureInfo.InvariantCulture);
                contents["observation_height"] = encodedImage.Height.ToString(CultureInfo.InvariantCulture);
            }
        }

        var envelope = new ClsTrackLogEnvelope(
        [
            new ClsTrackLogItem(occurredAtUtc.ToUnixTimeSeconds(), contents)
        ]);

        return JsonSerializer.Serialize(envelope);
    }

    private static ErrorLogUploadOptions LoadDefaultOptions()
    {
        var assembly = typeof(TencentClsErrorLogUploadService).Assembly;
        var metadata = assembly
            .GetCustomAttributes<AssemblyMetadataAttribute>()
            .Where(attr => !string.IsNullOrWhiteSpace(attr.Key))
            .GroupBy(attr => attr.Key, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => group.Last().Value ?? string.Empty, StringComparer.Ordinal);

        metadata.TryGetValue(RegionMetadataKey, out var region);
        metadata.TryGetValue(TopicIdMetadataKey, out var topicId);

        var enabledInBuild = true;
#if DEBUG
        enabledInBuild = string.Equals(
            Environment.GetEnvironmentVariable(DebugEnableEnvVar),
            "1",
            StringComparison.Ordinal);
#endif

        return new ErrorLogUploadOptions
        {
            Region = region?.Trim() ?? string.Empty,
            TopicId = topicId?.Trim() ?? string.Empty,
            EnabledInCurrentBuild = enabledInBuild
        };
    }

    private static Mat ResizeToFit(Mat source, int maxWidth, int maxHeight)
    {
        var boundedMaxWidth = Math.Max(1, maxWidth);
        var boundedMaxHeight = Math.Max(1, maxHeight);
        if (source.Width <= boundedMaxWidth && source.Height <= boundedMaxHeight)
        {
            return source.Clone();
        }

        var scale = Math.Min((double)boundedMaxWidth / source.Width, (double)boundedMaxHeight / source.Height);
        var targetWidth = Math.Clamp((int)Math.Round(source.Width * scale), 1, boundedMaxWidth);
        var targetHeight = Math.Clamp((int)Math.Round(source.Height * scale), 1, boundedMaxHeight);

        var resized = new Mat();
        Cv2.Resize(source, resized, new Size(targetWidth, targetHeight), 0, 0, InterpolationFlags.Area);
        return resized;
    }

    private static bool TryEncodeMatWithinLimit(
        Mat image,
        int[] qualities,
        int maxBase64Chars,
        out EncodedObservationImage? result)
    {
        foreach (var quality in qualities)
        {
            if (TryEncodeFormat(image, ".webp", "image/webp", ImwriteFlags.WebPQuality, quality, maxBase64Chars, out result))
            {
                return true;
            }
        }

        foreach (var quality in qualities)
        {
            if (TryEncodeFormat(image, ".jpg", "image/jpeg", ImwriteFlags.JpegQuality, quality, maxBase64Chars, out result))
            {
                return true;
            }
        }

        result = null;
        return false;
    }

    private static bool TryEncodeFormat(
        Mat image,
        string extension,
        string mimeType,
        ImwriteFlags qualityFlag,
        int quality,
        int maxBase64Chars,
        out EncodedObservationImage? result)
    {
        try
        {
            Cv2.ImEncode(extension, image, out var bytes, [new ImageEncodingParam(qualityFlag, quality)]);
            if (bytes is { Length: > 0 })
            {
                var estimatedBase64Length = ((bytes.Length + 2) / 3) * 4;
                if (maxBase64Chars <= 0 || estimatedBase64Length <= maxBase64Chars)
                {
                    result = new EncodedObservationImage(
                        mimeType,
                        image.Width,
                        image.Height,
                        bytes.Length,
                        Convert.ToBase64String(bytes),
                        null);
                    return true;
                }
            }
        }
        catch (OpenCVException)
        {
            // Fallback to next codec or quality.
        }

        result = null;
        return false;
    }

    private static string NormalizeFingerprint(ErrorLogUploadRequest request)
    {
        var key = string.IsNullOrWhiteSpace(request.FingerprintKey)
            ? ToSourceKey(request.Source)
            : request.FingerprintKey.Trim();
        return SanitizeAndTruncateText(key, 256);
    }

    private static string ToSourceKey(ErrorLogUploadSource source) => source switch
    {
        ErrorLogUploadSource.AutoTaskFailure => "auto_task_failure",
        ErrorLogUploadSource.ScriptFailure => "script_failure",
        ErrorLogUploadSource.UnhandledException => "unhandled_exception",
        _ => "unknown"
    };

    private static string SafeField(string? value)
    {
        return string.IsNullOrWhiteSpace(value) ? string.Empty : SanitizeText(value.Trim());
    }

    private static void AddIfNotEmpty(Dictionary<string, string> dictionary, string key, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            dictionary[key] = value.Trim();
        }
    }

    private static async Task<string> SafeReadResponseAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            return await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception)
        {
            return string.Empty;
        }
    }

    [GeneratedRegex(@"([A-Za-z]:\\Users\\)([^\\\r\n""']+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WindowsBackslashUserPathRegex();

    [GeneratedRegex(@"([A-Za-z]:/Users/)([^/\r\n""']+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WindowsForwardSlashUserPathRegex();

    private sealed record ClsTrackLogEnvelope(ClsTrackLogItem[] logs);

    private sealed record ClsTrackLogItem(long time, Dictionary<string, string> contents);

    internal sealed record EncodedObservationImage(
        string MimeType,
        int Width,
        int Height,
        int ByteLength,
        string? Base64,
        string? Status)
    {
        public static EncodedObservationImage OmittedTooLarge(int width, int height)
        {
            return new EncodedObservationImage(string.Empty, width, height, 0, null, "omitted_too_large");
        }
    }
}
