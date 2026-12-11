using System.Net;
using System.Text;
using System.Text.Json;
using BetterBTD.Services.Diagnostics;
using OpenCvSharp;

namespace BetterBTD.Tests.Services;

public sealed class TencentClsErrorLogUploadServiceTests
{
    [Fact]
    public async Task UploadAsync_SendsExpectedClsTrackLogPayloadWithSanitizedTextAndBoundedObservation()
    {
        var tempDir = CreateTemporaryDirectory();
        try
        {
            var imagePath = Path.Combine(tempDir, "observation.png");
            using (var oversized = new Mat(1440, 2560, MatType.CV_8UC3, new Scalar(30, 120, 210)))
            {
                Cv2.Rectangle(oversized, new Rect(100, 100, 800, 500), new Scalar(250, 250, 250), -1);
                Assert.True(Cv2.ImWrite(imagePath, oversized));
            }

            var handler = new RecordingHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
            using var httpClient = new HttpClient(handler);
            var clock = new AdvanceableTimeProvider(new DateTimeOffset(2026, 12, 11, 11, 30, 0, TimeSpan.Zero));
            var service = new TencentClsErrorLogUploadService(
                new ErrorLogUploadOptions
                {
                    Region = "ap-guangzhou",
                    TopicId = "a2b6c78a-4352-4c85-aaf3-79bcc569f717",
                    EnabledInCurrentBuild = true
                },
                isRuntimeLoggingEnabled: () => true,
                isErrorLogUploadEnabled: () => true,
                appVersionProvider: () => "1.2.3",
                uiLanguageProvider: () => "zh-CN",
                captureModeProvider: () => "WindowsGraphicsCapture",
                httpClient: httpClient,
                timeProvider: clock);

            var succeeded = await service.UploadAsync(new ErrorLogUploadRequest
            {
                Source = ErrorLogUploadSource.ScriptFailure,
                OccurredAt = clock.GetUtcNow(),
                FingerprintKey = "script|PlaceMonkey|WaitPlacement|TimeoutException",
                Message = @"Failed reading C:\Users\Alice\Scripts\demo.json",
                LogText = "Script: C:\\Users\\Alice\\Scripts\\demo.json\nAlt: D:/Users/Bob/test.log",
                ObservationImagePath = imagePath,
                Metadata = new Dictionary<string, string>
                {
                    ["command_type"] = "PlaceMonkey"
                }
            });

            Assert.True(succeeded);
            var sent = Assert.Single(handler.CapturedRequests);
            Assert.Equal(HttpMethod.Post, sent.Method);
            Assert.Equal(
                "https://ap-guangzhou.cls.tencentcs.com/tracklog?topic_id=a2b6c78a-4352-4c85-aaf3-79bcc569f717",
                sent.RequestUri);
            Assert.Equal("application/json", sent.ContentType);

            using var doc = JsonDocument.Parse(sent.Body);
            var logs = doc.RootElement.GetProperty("logs");
            Assert.Equal(1, logs.GetArrayLength());
            var entry = logs[0];
            Assert.Equal(clock.GetUtcNow().ToUnixTimeSeconds(), entry.GetProperty("time").GetInt64());

            var contents = entry.GetProperty("contents");
            Assert.Equal("1.2.3", contents.GetProperty("app_version").GetString());
            Assert.Equal("script_failure", contents.GetProperty("error_source").GetString());
            Assert.Equal("zh-CN", contents.GetProperty("ui_language").GetString());
            Assert.Equal("PlaceMonkey", contents.GetProperty("command_type").GetString());

            var message = contents.GetProperty("message").GetString();
            var logText = contents.GetProperty("log_text").GetString();
            Assert.DoesNotContain("Alice", message);
            Assert.DoesNotContain("Alice", logText);
            Assert.DoesNotContain("Bob", logText);
            Assert.Contains(@"C:\Users\<user>\Scripts\demo.json", logText);
            Assert.Contains("D:/Users/<user>/test.log", logText);

            var width = int.Parse(contents.GetProperty("observation_width").GetString()!);
            var height = int.Parse(contents.GetProperty("observation_height").GetString()!);
            Assert.Equal(1920, width);
            Assert.Equal(1080, height);

            var mime = contents.GetProperty("observation_mime").GetString();
            Assert.True(mime is "image/webp" or "image/jpeg");

            var base64 = contents.GetProperty("observation_base64").GetString();
            Assert.False(string.IsNullOrWhiteSpace(base64));
            var imageBytes = Convert.FromBase64String(base64!);
            using var decoded = Cv2.ImDecode(imageBytes, ImreadModes.Color);
            Assert.False(decoded.Empty());
            Assert.Equal(1920, decoded.Width);
            Assert.Equal(1080, decoded.Height);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void TryEncodeObservationImage_KeepsResolutionWhenWithin1920x1080()
    {
        var tempDir = CreateTemporaryDirectory();
        try
        {
            var imagePath = Path.Combine(tempDir, "observation.png");
            using (var frame = new Mat(720, 1280, MatType.CV_8UC3, new Scalar(20, 40, 60)))
            {
                Assert.True(Cv2.ImWrite(imagePath, frame));
            }

            var encoded = TencentClsErrorLogUploadService.TryEncodeObservationImage(
                imagePath,
                maxWidth: 1920,
                maxHeight: 1080,
                maxBase64Chars: 600_000);

            Assert.NotNull(encoded);
            Assert.NotNull(encoded.Base64);
            Assert.Equal(1280, encoded.Width);
            Assert.Equal(720, encoded.Height);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task UploadAsync_RespectsToggleBuildTestApiAndEmptyConfigGates()
    {
        var handler = new RecordingHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var httpClient = new HttpClient(handler);
        var runtimeLogging = true;
        var uploadEnabled = true;

        var service = new TencentClsErrorLogUploadService(
            new ErrorLogUploadOptions
            {
                Region = "ap-guangzhou",
                TopicId = "topic-1",
                EnabledInCurrentBuild = true
            },
            () => runtimeLogging,
            () => uploadEnabled,
            httpClient: httpClient);

        var request = new ErrorLogUploadRequest
        {
            Source = ErrorLogUploadSource.UnhandledException,
            FingerprintKey = "gate-test",
            LogText = "boom"
        };

        uploadEnabled = false;
        Assert.False(await service.UploadAsync(request));

        uploadEnabled = true;
        runtimeLogging = false;
        Assert.False(await service.UploadAsync(request));

        runtimeLogging = true;
        service.SetTestApiMode(true);
        Assert.False(await service.UploadAsync(request));

        service.SetTestApiMode(false);
        Assert.True(await service.UploadAsync(request));
        Assert.Single(handler.CapturedRequests);

        var disabledBuildService = new TencentClsErrorLogUploadService(
            new ErrorLogUploadOptions
            {
                Region = "ap-guangzhou",
                TopicId = "topic-1",
                EnabledInCurrentBuild = false
            },
            () => true,
            () => true,
            httpClient: httpClient);
        Assert.False(await disabledBuildService.UploadAsync(request));
    }

    [Fact]
    public async Task UploadAsync_EnforcesFingerprintCooldownAndHourlyDailyQuotas()
    {
        var handler = new RecordingHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var httpClient = new HttpClient(handler);
        var clock = new AdvanceableTimeProvider(new DateTimeOffset(2026, 12, 11, 10, 0, 0, TimeSpan.Zero));

        var service = new TencentClsErrorLogUploadService(
            new ErrorLogUploadOptions
            {
                Region = "ap-guangzhou",
                TopicId = "topic-1",
                EnabledInCurrentBuild = true,
                FingerprintCooldown = TimeSpan.FromMinutes(10),
                MaxUploadsPerHour = 2,
                MaxUploadsPerDay = 3
            },
            () => true,
            () => true,
            httpClient: httpClient,
            timeProvider: clock);

        Assert.True(await service.UploadAsync(CreateRequest("fp-a")));
        Assert.False(await service.UploadAsync(CreateRequest("fp-a")));

        clock.Advance(TimeSpan.FromMinutes(11));
        Assert.True(await service.UploadAsync(CreateRequest("fp-a")));
        Assert.False(await service.UploadAsync(CreateRequest("fp-b")));

        clock.Advance(TimeSpan.FromHours(1));
        Assert.True(await service.UploadAsync(CreateRequest("fp-b")));
        Assert.False(await service.UploadAsync(CreateRequest("fp-c")));

        clock.Advance(TimeSpan.FromHours(24));
        Assert.True(await service.UploadAsync(CreateRequest("fp-c")));
        Assert.Equal(4, handler.CapturedRequests.Count);
    }

    [Fact]
    public async Task UploadAsync_ReturnsFalseWithoutThrowingOnHttpFailure()
    {
        var handler = new RecordingHttpMessageHandler(_ => throw new HttpRequestException("offline"));
        using var httpClient = new HttpClient(handler);
        var service = new TencentClsErrorLogUploadService(
            new ErrorLogUploadOptions
            {
                Region = "ap-guangzhou",
                TopicId = "topic-1",
                EnabledInCurrentBuild = true
            },
            () => true,
            () => true,
            httpClient: httpClient);

        var ok = await service.UploadAsync(CreateRequest("net-error"));
        Assert.False(ok);
    }

    [Fact]
    public void SanitizeAndTruncateText_PreservesHeadAndTailWhenTooLong()
    {
        var input = "HEADER_START\n" + new string('x', 500) + "\nEXCEPTION_TAIL";
        var truncated = TencentClsErrorLogUploadService.SanitizeAndTruncateText(input, 100);

        Assert.True(truncated.Length <= 100);
        Assert.StartsWith("HEADER_START", truncated);
        Assert.Contains("...[truncated]...", truncated);
        Assert.EndsWith("EXCEPTION_TAIL", truncated);
    }

    [Fact]
    public void UnhandledExceptionCoordinator_DeduplicatesSameExceptionInstanceAndOmitsObservation()
    {
        var requests = new List<ErrorLogUploadRequest>();
        var recorder = new DelegateUploadService(requests.Add);
        using var coordinator = new UnhandledExceptionReportingCoordinator(recorder);

        var exception = new InvalidOperationException("unexpected crash");
        Assert.True(coordinator.ReportException("DispatcherUnhandledException", exception, isTerminating: true, waitSynchronously: true));
        Assert.False(coordinator.ReportException("AppDomainUnhandledException", exception, isTerminating: true, waitSynchronously: true));

        var request = Assert.Single(requests);
        Assert.Equal(ErrorLogUploadSource.UnhandledException, request.Source);
        Assert.Null(request.ObservationImagePath);
        Assert.Contains("InvalidOperationException", request.LogText);
        Assert.Contains("unexpected crash", request.LogText);
    }

    private static ErrorLogUploadRequest CreateRequest(string fingerprint)
    {
        return new ErrorLogUploadRequest
        {
            Source = ErrorLogUploadSource.AutoTaskFailure,
            FingerprintKey = fingerprint,
            Message = "failure",
            LogText = "details"
        };
    }

    private static string CreateTemporaryDirectory()
    {
        var path = Path.Combine(Path.GetTempPath(), "BetterBTD.Tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    private sealed record CapturedHttpRequest(HttpMethod Method, string RequestUri, string ContentType, string Body);

    private sealed class RecordingHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        public List<CapturedHttpRequest> CapturedRequests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null
                ? string.Empty
                : await request.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            CapturedRequests.Add(new CapturedHttpRequest(
                request.Method,
                request.RequestUri?.ToString() ?? string.Empty,
                request.Content?.Headers.ContentType?.MediaType ?? string.Empty,
                body));
            return responder(request);
        }
    }

    private sealed class AdvanceableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }

    private sealed class DelegateUploadService(Action<ErrorLogUploadRequest> onUpload) : IErrorLogUploadService
    {
        public void QueueUpload(ErrorLogUploadRequest request) => onUpload(request);

        public Task<bool> UploadAsync(ErrorLogUploadRequest request, CancellationToken cancellationToken = default)
        {
            onUpload(request);
            return Task.FromResult(true);
        }

        public Task FlushAsync(TimeSpan timeout) => Task.CompletedTask;

        public void SetTestApiMode(bool enabled)
        {
        }
    }
}
