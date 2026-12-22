using System.Net;
using BetterBTD.Services.Start.Capture;
using System.Threading.Channels;
using BetterBTD.Services.MyScripts;
using System.Security.Cryptography;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using BetterBTD.Core.RobotControl;
using BetterBTD.Models.RobotControl;

namespace BetterBTD.Services.Tasks.RobotControl;

public sealed class RobotTaskHttpServer
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters =
        {
            new JsonStringEnumConverter()
        }
    };

    private readonly RobotTaskCoordinator _coordinator;
    private readonly ManagedScriptLibraryService? _library;
    private readonly object _syncRoot = new();
    private readonly HashSet<Task> _requestTasks = [];
    private readonly SemaphoreSlim _screenshotGate = new(1, 1);

    private HttpListener? _listener;
    private CancellationTokenSource? _cancellationSource;
    private Task? _listenTask;
    private byte[]? _authorization;
    private string _listenUrl = string.Empty;

    public RobotTaskHttpServer()
        : this(RobotTaskCoordinator.Instance)
    {
    }

    internal RobotTaskHttpServer(RobotTaskCoordinator coordinator, ManagedScriptLibraryService? library = null)
    {
        _library = library;
        _coordinator = coordinator ?? throw new ArgumentNullException(nameof(coordinator));
    }

    public bool IsRunning
    {
        get
        {
            lock (_syncRoot)
            {
                return _listener is not null;
            }
        }
    }

    public string ListenUrl
    {
        get
        {
            lock (_syncRoot)
            {
                return _listenUrl;
            }
        }
    }

    public Task StartAsync(
        string listenUrl,
        string? accessToken,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var normalizedListenUrl = NormalizeListenUrl(listenUrl);
        var listenerPrefix = ToListenerPrefix(normalizedListenUrl);
        var authorization = GetAuthorization(accessToken);

        lock (_syncRoot)
        {
            if (_listener is not null)
            {
                throw new InvalidOperationException("Robot task HTTP server is already running.");
            }

            var listener = new HttpListener();
            listener.Prefixes.Add(listenerPrefix);
            var cancellationSource = new CancellationTokenSource();
            try
            {
                listener.Start();
                cancellationToken.ThrowIfCancellationRequested();
            }
            catch (HttpListenerException ex) when (ex.ErrorCode == 5)
            {
                listener.Close();
                cancellationSource.Dispose();
                throw new InvalidOperationException(
                    $"Access denied when binding '{listenerPrefix}'. Run BetterBTD as administrator or reserve the URL with 'netsh http add urlacl url={listenerPrefix} user=Everyone'.",
                    ex);
            }
            catch
            {
                listener.Close();
                cancellationSource.Dispose();
                throw;
            }

            _authorization = authorization;
            _listener = listener;
            _listenUrl = normalizedListenUrl;
            _cancellationSource = cancellationSource;
            _listenTask = Task.Run(() => ListenLoopAsync(listener, cancellationSource.Token), CancellationToken.None);
        }

        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        HttpListener? listener;
        Task? listenTask;
        CancellationTokenSource? cancellationSource;

        lock (_syncRoot)
        {
            listener = _listener;
            listenTask = _listenTask;
            cancellationSource = _cancellationSource;

            _listener = null;
            _listenTask = null;
            _cancellationSource = null;
            _authorization = null;
            _listenUrl = string.Empty;
        }

        if (listener is null)
        {
            return;
        }

        cancellationSource?.Cancel();
        listener.Close();

        if (listenTask is not null)
        {
            try
            {
                await listenTask.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (ObjectDisposedException)
            {
            }
            catch (HttpListenerException)
            {
            }
        }

        Task[] requestTasks;
        lock (_syncRoot)
        {
            requestTasks = _requestTasks.ToArray();
        }

        if (requestTasks.Length > 0)
        {
            await Task.WhenAll(requestTasks.Select(IgnoreRequestShutdownExceptionsAsync)).ConfigureAwait(false);
        }

        DeploymentOverlay.ClearPreview();
        cancellationSource?.Dispose();
    }

    private async Task ListenLoopAsync(HttpListener listener, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && listener.IsListening)
        {
            HttpListenerContext context;
            try
            {
                context = await listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (
                cancellationToken.IsCancellationRequested &&
                ex is ObjectDisposedException or HttpListenerException or InvalidOperationException)
            {
                break;
            }

            var requestTask = Task.Run(() => HandleContextAsync(context, cancellationToken), CancellationToken.None);
            lock (_syncRoot)
            {
                _requestTasks.Add(requestTask);
            }

            _ = requestTask.ContinueWith(
                completedTask =>
                {
                    lock (_syncRoot)
                    {
                        _requestTasks.Remove(completedTask);
                    }
                },
                CancellationToken.None,
                TaskContinuationOptions.ExecuteSynchronously,
                TaskScheduler.Default);
        }
    }

    private static async Task IgnoreRequestShutdownExceptionsAsync(Task task)
    {
        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception ex) when (
            ex is IOException or
                ObjectDisposedException or
                HttpListenerException or
                InvalidOperationException or
                OperationCanceledException)
        {
        }
    }

    private async Task HandleContextAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        try
        {
            await DispatchAsync(context, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidDataException or FileNotFoundException)
        {
            await WriteJsonAsync(context, HttpStatusCode.BadRequest,
                new { code = RobotActionErrorCodes.InvalidParameter, message = "Cannot read task or script data." },
                cancellationToken).ConfigureAwait(false);
        }
        catch (JsonException ex)
        {
            await WriteJsonAsync(context, HttpStatusCode.BadRequest,
                new { code = RobotActionErrorCodes.InvalidParameter, message = ex.Path is null && ex.LineNumber is null ? ex.Message : "Invalid JSON payload." },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            await WriteJsonAsync(
                    context,
                    HttpStatusCode.InternalServerError,
                    new
                    {
                        code = RobotActionErrorCodes.Failed,
                        message = "Robot request failed."
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        finally
        {
            try
            {
                context.Response.Close();
            }
            catch (Exception ex) when (
                ex is ObjectDisposedException or
                    HttpListenerException or
                    InvalidOperationException)
            {
            }
        }
    }

    internal sealed class AlertFilter
    {
        private string? _operation;
        private string? _condition;

        public void Update(RobotTaskStatusSnapshot status, Action<string> emit)
        {
            var result = status.LastResult;
            if (result?.Status is RobotActionExecutionStatus.Failed or RobotActionExecutionStatus.TimedOut &&
                result.OperationId != _operation)
            {
                _operation = result.OperationId;
                emit(result.Status.ToString());
            }
            var game = status.GameState;
            var condition = !game.IsFresh ? "capture" :
                game.PopupId is "coop_reconnecting" or "coop_rejoin_confirm" ? "reconnect" : null;
            if (condition != _condition && condition is not null)
                emit(condition);
            _condition = condition;
        }
    }

    private async Task StreamEventsAsync(HttpListenerResponse response, CancellationToken token)
    {
        response.ContentType = "text/event-stream";
        response.SendChunked = true;
        var queue = Channel.CreateBounded<string>(new BoundedChannelOptions(16)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.DropOldest
        });
        var filter = new AlertFilter();
        void Changed(object? sender, RobotTaskStatusSnapshot status)
        {
            lock (filter)
                filter.Update(status, kind => queue.Writer.TryWrite("data: " +
                    JsonSerializer.Serialize(new { kind, at = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() }) + "\n\n"));
        }

        _coordinator.StatusChanged += Changed;
        try
        {
            Changed(null, _coordinator.GetStatusSnapshot());
            var message = ": ready\n\n";
            while (!token.IsCancellationRequested)
            {
                await response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(message), token).ConfigureAwait(false);
                using var heartbeat = CancellationTokenSource.CreateLinkedTokenSource(token);
                heartbeat.CancelAfter(TimeSpan.FromSeconds(5));
                try
                {
                    message = await queue.Reader.ReadAsync(heartbeat.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                {
                    message = ": heartbeat\n\n";
                }
            }
        }
        catch (Exception ex) when (ex is HttpListenerException or IOException || token.IsCancellationRequested)
        {
            // Client disconnected or listener stopped.
        }
        finally
        {
            _coordinator.StatusChanged -= Changed;
        }
    }

    private async Task DispatchAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        var request = context.Request;
        context.Response.Headers["Cache-Control"] = "no-store";
        if (request.Headers["Origin"] is not null ||
            _authorization is null ||
            !CryptographicOperations.FixedTimeEquals(_authorization,
                Encoding.UTF8.GetBytes(request.Headers["Authorization"] ?? string.Empty)))
        {
            await WriteJsonAsync(context, HttpStatusCode.Unauthorized, new { code = "Unauthorized" }, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var pathSegments = request.Url?.AbsolutePath
            .Trim('/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            ?? [];

        if (request.HttpMethod == "GET" && IsPath(pathSegments, "api", "robot-task", "events"))
        {
            if (!request.IsLocal)
            {
                context.Response.StatusCode = (int)HttpStatusCode.Forbidden;
                return;
            }
            await StreamEventsAsync(context.Response, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (request.HttpMethod == "GET" && IsPath(pathSegments, "api", "robot-task", "deployment-overlay.png"))
        {
            var png = await DeploymentOverlay.CaptureAsync(cancellationToken).ConfigureAwait(false);
            if (png == null)
            {
                context.Response.StatusCode = (int)HttpStatusCode.NoContent;
                return;
            }
            context.Response.ContentType = "image/png";
            context.Response.ContentLength64 = png.Length;
            await context.Response.OutputStream.WriteAsync(png, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (request.HttpMethod == "GET" && IsPath(pathSegments, "api", "robot-task", "screenshot"))
        {
            var screenshot = await CaptureScreenshotAsync(cancellationToken).ConfigureAwait(false);
            if (screenshot is not null)
            {
                await WriteJsonAsync(context, HttpStatusCode.OK, screenshot, cancellationToken).ConfigureAwait(false);
                return;
            }
            await WriteJsonAsync(context, HttpStatusCode.ServiceUnavailable, new { code = "NoFreshFrame" },
                cancellationToken).ConfigureAwait(false);
            return;
        }

        if (request.HttpMethod == "GET" && IsPath(pathSegments, "api", "robot-task", "game"))
        {
            var state = await _coordinator.ObserveAsync(cancellationToken).ConfigureAwait(false);
            await WriteJsonAsync(context, HttpStatusCode.OK, state, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (request.HttpMethod == "DELETE" && IsPath(pathSegments, "api", "robot-task", "deployment-preview"))
        {
            DeploymentOverlay.ClearPreview();
            await WriteJsonAsync(context, HttpStatusCode.OK, new { enabled = false }, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (request.HttpMethod == "POST" && pathSegments.Length == 5 && pathSegments[4] == "deployment-preview" &&
            IsPathPrefix(pathSegments, "api", "robot-task", "scripts"))
        {
            var plan = RobotScriptAction.Plan(_library ?? ManagedScriptLibraryService.Instance,
                Uri.UnescapeDataString(pathSegments[3]));
            var enabled = plan != null && _coordinator.GetStatusSnapshot().CurrentOperation == null &&
                DeploymentOverlay.OpenPreview(plan) != null;
            await WriteJsonAsync(context, plan == null ? HttpStatusCode.NotFound :
                enabled ? HttpStatusCode.OK : HttpStatusCode.Conflict,
                new { enabled, plan?.PlanRevision }, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (request.HttpMethod == "GET" && pathSegments.Length == 5 && pathSegments[4] == "deployment-plan" &&
            IsPathPrefix(pathSegments, "api", "robot-task", "scripts"))
        {
            var plan = RobotScriptAction.Plan(_library ?? ManagedScriptLibraryService.Instance,
                Uri.UnescapeDataString(pathSegments[3]));
            await WriteJsonAsync(context, plan is null ? HttpStatusCode.NotFound : HttpStatusCode.OK,
                plan, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (request.HttpMethod == "GET" && pathSegments.Length is 3 or 4 &&
            IsPathPrefix(pathSegments, "api", "robot-task", "scripts"))
        {
            var library = _library ?? ManagedScriptLibraryService.Instance;
            var data = pathSegments.Length == 3
                ? RobotScriptAction.Search(RobotScriptAction.GetScripts(library), request.QueryString)
                : pathSegments[3] == "filters"
                    ? RobotScriptAction.Filters(RobotScriptAction.GetScripts(library))
                    : RobotScriptAction.Detail(library, Uri.UnescapeDataString(pathSegments[3]));
            await WriteJsonAsync(context, data is null ? HttpStatusCode.NotFound : HttpStatusCode.OK,
                data, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (pathSegments.Length is 4 or 5 && IsPathPrefix(pathSegments, "api", "robot-task", "tasks"))
        {
            await TaskEndpointAsync(context, pathSegments, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (request.HttpMethod == "GET" && IsPath(pathSegments, "api", "robot-task", "tasks"))
        {
            await WriteJsonAsync(context, HttpStatusCode.OK,
                new { tasks = RobotAutoTaskAction.GetTasks() }, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (request.HttpMethod == "POST" && pathSegments.Length == 5 &&
            IsPathPrefix(pathSegments, "api", "robot-task", "operations") && pathSegments[4] == "cancel")
        {
            var cancelled = _coordinator.TryCancel(pathSegments[3]);
            await WriteJsonAsync(context, cancelled ? HttpStatusCode.Accepted : HttpStatusCode.Conflict,
                new { operationId = pathSegments[3], cancellationRequested = cancelled }, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (request.HttpMethod.Equals("GET", StringComparison.OrdinalIgnoreCase) &&
            IsPath(pathSegments, "api", "robot-task", "status"))
        {
            await WriteJsonAsync(context, HttpStatusCode.OK, _coordinator.GetStatusSnapshot(), cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (request.HttpMethod.Equals("GET", StringComparison.OrdinalIgnoreCase) &&
            IsPath(pathSegments, "api", "robot-task", "actions"))
        {
            await WriteJsonAsync(
                    context,
                    HttpStatusCode.OK,
                    new
                    {
                        actions = _coordinator.GetActionMetadata()
                    },
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (request.HttpMethod.Equals("GET", StringComparison.OrdinalIgnoreCase) &&
            IsPath(pathSegments, "api", "robot-task", "operations", "current"))
        {
            await WriteJsonAsync(
                    context,
                    HttpStatusCode.OK,
                    _coordinator.GetStatusSnapshot().CurrentOperation,
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (request.HttpMethod.Equals("GET", StringComparison.OrdinalIgnoreCase) &&
            IsPath(pathSegments, "api", "robot-task", "operations", "last"))
        {
            await WriteJsonAsync(
                    context,
                    HttpStatusCode.OK,
                    _coordinator.GetStatusSnapshot().LastResult,
                    cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        if (request.HttpMethod == "GET" && pathSegments.Length == 4 &&
            IsPathPrefix(pathSegments, "api", "robot-task", "operations"))
        {
            var operation = _coordinator.FindOperation(pathSegments[3]);
            await WriteJsonAsync(context, operation is null ? HttpStatusCode.NotFound : HttpStatusCode.OK,
                operation, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (request.HttpMethod.Equals("POST", StringComparison.OrdinalIgnoreCase) &&
            pathSegments.Length == 5 &&
            IsPathPrefix(pathSegments, "api", "robot-task", "actions") &&
            (string.Equals(pathSegments[4], "execute", StringComparison.OrdinalIgnoreCase) ||
             string.Equals(pathSegments[4], "start", StringComparison.OrdinalIgnoreCase)))
        {
            var actionKey = WebUtility.UrlDecode(pathSegments[3]);
            var actionRequest = await ReadActionRequestAsync(context, actionKey, cancellationToken)
                .ConfigureAwait(false);
            if (pathSegments[4].Equals("start", StringComparison.OrdinalIgnoreCase))
            {
                await StartActionAsync(context, actionRequest, cancellationToken).ConfigureAwait(false);
                return;
            }

            var response = await _coordinator
                .ExecuteActionAsync(actionKey, actionRequest, cancellationToken)
                .ConfigureAwait(false);

            await WriteJsonAsync(context, ResolveStatusCode(response), response, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        await WriteJsonAsync(
                context,
                HttpStatusCode.NotFound,
                new
                {
                    code = RobotActionErrorCodes.InvalidAction,
                    message = "Robot task endpoint was not found."
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task TaskEndpointAsync(HttpListenerContext context, string[] path, CancellationToken token)
    {
        var key = path[3].ToLowerInvariant();
        var resource = path.Length == 5 ? path[4] : "";
        var method = context.Request.HttpMethod;
        if (!RobotAutoTaskAction.GetTasks().Contains(key) || (method, resource) is not
            (("GET", "" or "config" or "bindings") or ("PUT", "config" or "bindings") or ("POST", "validate")))
        {
            await WriteJsonAsync(context, HttpStatusCode.NotFound, new { code = "NotFound" }, token).ConfigureAwait(false);
            return;
        }
        if (resource == "")
        {
            await WriteJsonAsync(context, HttpStatusCode.OK, RobotTaskConfiguration.Describe(key), token).ConfigureAwait(false);
            return;
        }
        if (_coordinator.Configuration is not { } configuration)
        {
            await WriteJsonAsync(context, HttpStatusCode.Conflict, new { code = "Unavailable" }, token).ConfigureAwait(false);
            return;
        }

        JsonElement? body = method == "GET" ? null :
            await JsonSerializer.DeserializeAsync<JsonElement>(context.Request.InputStream, JsonOptions, token).ConfigureAwait(false);
        async Task<object> HandleAsync() => resource switch
        {
            "config" => await configuration.ConfigAsync(key, body, token).ConfigureAwait(false),
            "bindings" => configuration.Bindings(key, body),
            _ => await configuration.ValidateAsync(key, body.GetValueOrDefault(), token).ConfigureAwait(false)
        };

        try
        {
            var result = method == "PUT"
                ? await _coordinator.WithIdleRobotAsync(HandleAsync, token).ConfigureAwait(false)
                : await HandleAsync().ConfigureAwait(false);
            await WriteJsonAsync(context, result is null ? HttpStatusCode.Conflict : HttpStatusCode.OK,
                result ?? new { code = RobotActionErrorCodes.Busy }, token).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            await WriteJsonAsync(context, HttpStatusCode.BadRequest,
                new { code = RobotActionErrorCodes.InvalidParameter, message = ex.Message }, token).ConfigureAwait(false);
        }
    }

    private async Task StartActionAsync(HttpListenerContext context, RobotActionRequest request, CancellationToken token)
    {
        var started = new TaskCompletionSource<RobotOperationSnapshot>(TaskCreationOptions.RunContinuationsAsynchronously);
        var execution = Task.Run(() => _coordinator.ExecuteActionAsync(request.Action, request, token,
            operation => started.TrySetResult(operation)), CancellationToken.None);
        await Task.WhenAny(started.Task, execution).ConfigureAwait(false);
        if (!started.Task.IsCompletedSuccessfully)
        {
            var rejected = await execution.ConfigureAwait(false);
            await WriteJsonAsync(context, ResolveStatusCode(rejected), rejected, token).ConfigureAwait(false);
            return;
        }

        // Finish the HTTP response now, but keep the action in the shutdown drain even if the client disconnects.
        try
        {
            await WriteJsonAsync(context, HttpStatusCode.Accepted, await started.Task.ConfigureAwait(false), token)
                .ConfigureAwait(false);
            context.Response.Close();
        }
        finally
        {
            await execution.ConfigureAwait(false);
        }
    }

    private static async Task<RobotActionRequest> ReadActionRequestAsync(
        HttpListenerContext context,
        string actionKey,
        CancellationToken cancellationToken)
    {
        if (!context.Request.HasEntityBody)
        {
            return new RobotActionRequest
            {
                Action = actionKey
            };
        }

        using var reader = new StreamReader(context.Request.InputStream, context.Request.ContentEncoding);
        var body = await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(body))
        {
            return new RobotActionRequest
            {
                Action = actionKey
            };
        }

        var payload = JsonSerializer.Deserialize<RobotActionHttpRequestPayload>(body, JsonOptions)
            ?? new RobotActionHttpRequestPayload();

        return new RobotActionRequest
        {
            RequestId = payload.RequestId ?? string.Empty,
            Action = actionKey,
            Parameters = payload.Parameters ?? new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase)
        };
    }

    private static async Task WriteJsonAsync(
        HttpListenerContext context,
        HttpStatusCode statusCode,
        object? value,
        CancellationToken cancellationToken)
    {
        context.Response.StatusCode = (int)statusCode;
        context.Response.ContentType = "application/json; charset=utf-8";

        var json = JsonSerializer.Serialize(value, JsonOptions);
        var bytes = Encoding.UTF8.GetBytes(json);
        context.Response.ContentLength64 = bytes.Length;
        await context.Response.OutputStream.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
    }

    private static HttpStatusCode ResolveStatusCode(RobotActionResponse response)
    {
        if (response.Accepted)
        {
            return HttpStatusCode.OK;
        }

        return response.Code switch
        {
            RobotActionErrorCodes.InvalidAction => HttpStatusCode.NotFound,
            RobotActionErrorCodes.InvalidParameter => HttpStatusCode.BadRequest,
            RobotActionErrorCodes.TaskNotRunning => HttpStatusCode.ServiceUnavailable,
            RobotActionErrorCodes.Busy => HttpStatusCode.Conflict,
            RobotActionErrorCodes.InvalidGameState => HttpStatusCode.Conflict,
            RobotActionErrorCodes.UiAutomationRequired => HttpStatusCode.Conflict,
            _ => HttpStatusCode.BadRequest
        };
    }

    private static bool IsPath(IReadOnlyList<string> segments, params string[] expected)
    {
        return segments.Count == expected.Length && IsPathPrefix(segments, expected);
    }

    private static bool IsPathPrefix(IReadOnlyList<string> segments, params string[] expected)
    {
        if (segments.Count < expected.Length)
        {
            return false;
        }

        for (var index = 0; index < expected.Length; index++)
        {
            if (!string.Equals(segments[index], expected[index], StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }
        }

        return true;
    }

    internal static byte[] GetAuthorization(string? token)
    {
        if (string.IsNullOrEmpty(token) ||
            token.Length < RobotTaskConstants.MinAccessTokenLength ||
            token.Any(c => c < 33 || c > 126))
        {
            throw new InvalidOperationException(
                $"Set the robot access token to at least {RobotTaskConstants.MinAccessTokenLength} printable ASCII characters without spaces.");
        }

        return Encoding.UTF8.GetBytes($"Bearer {token}");
    }

    internal static string NormalizeListenUrl(string listenUrl)
    {
        var normalized = string.IsNullOrWhiteSpace(listenUrl)
            ? RobotTaskConstants.DefaultListenUrl
            : listenUrl.Trim();

        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri) ||
            uri.Scheme != Uri.UriSchemeHttp || uri.PathAndQuery != "/" ||
            uri.Fragment.Length != 0 || uri.UserInfo.Length != 0 ||
            (!uri.IsLoopback && uri.HostNameType != UriHostNameType.IPv4))
        {
            throw new InvalidOperationException($"Robot task listen URL '{listenUrl}' is invalid. Use an HTTP root URL with localhost or an IPv4 address.");
        }

        return normalized.EndsWith("/", StringComparison.Ordinal) ? normalized : $"{normalized}/";
    }

    internal static string ToListenerPrefix(string normalizedListenUrl)
    {
        var uri = new Uri(normalizedListenUrl);
        if (IPAddress.TryParse(uri.Host, out var ipAddress) && ipAddress.Equals(IPAddress.Any))
        {
            return $"http://+:{uri.Port}/";
        }

        return normalizedListenUrl;
    }

    private sealed class RobotActionHttpRequestPayload
    {
        public string? RequestId { get; set; }

        public Dictionary<string, object?>? Parameters { get; set; }
    }

    private async Task<object?> CaptureScreenshotAsync(CancellationToken token)
    {
        // Queue before cloning so overlapping requests cannot retain a backlog of stale frames.
        await _screenshotGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (!_coordinator.Capture.TryReadFrame(null, out var frame, out var info) || frame is null)
                return null;

            using (frame)
            {
                var screenshot = EncodeScreenshot(frame, info);
                return info.ValidUntil > DateTimeOffset.UtcNow ? screenshot : null;
            }
        }
        finally
        {
            _screenshotGate.Release();
        }
    }

    internal static object EncodeScreenshot(OpenCvSharp.Mat frame, CaptureFrameInfo info)
    {
        var vision = CaptureAnalysis.AutoVisionFrames.Read(frame);
        var state = AutoTasks.GameUiStateService.Observe(vision, info.Sequence, info.CapturedAt, validUntil: info.ValidUntil);
        // Capture alpha is not guaranteed to be opaque.
        using var bgr = new OpenCvSharp.Mat();
        if (frame.Channels() == 4)
            OpenCvSharp.Cv2.CvtColor(frame, bgr, OpenCvSharp.ColorConversionCodes.BGRA2BGR);
        OpenCvSharp.Cv2.ImEncode(".png", bgr.Empty() ? frame : bgr, out var png);
        return new
        {
            info.CapturedAt, info.ValidUntil, sourceFrameSequence = info.Sequence,
            frame.Width, frame.Height,
            gameArea = new { x = 0, y = 0, frame.Width, frame.Height },
            referenceWidth = 1920, referenceHeight = 1080,
            game = RobotGameStateSnapshot.From(state),
            mimeType = "image/png",
            imageBase64 = png
        };
    }
}
