using System.Net;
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
    private readonly object _syncRoot = new();
    private readonly HashSet<Task> _requestTasks = [];

    private HttpListener? _listener;
    private CancellationTokenSource? _cancellationSource;
    private Task? _listenTask;
    private readonly string? _token;
    private byte[]? _authorization;
    private string _listenUrl = string.Empty;

    public RobotTaskHttpServer()
        : this(RobotTaskCoordinator.Instance)
    {
    }

    internal RobotTaskHttpServer(RobotTaskCoordinator coordinator)
        : this(coordinator, Environment.GetEnvironmentVariable("BETTERBTD_ROBOT_TOKEN"))
    {
    }

    internal RobotTaskHttpServer(RobotTaskCoordinator coordinator, string? token)
    {
        _token = token;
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

    public Task StartAsync(string listenUrl, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var normalizedListenUrl = NormalizeListenUrl(listenUrl);
        var authorization = GetAuthorization(new Uri(normalizedListenUrl), _token);

        lock (_syncRoot)
        {
            if (_listener is not null)
            {
                throw new InvalidOperationException("Robot task HTTP server is already running.");
            }

            var listener = new HttpListener();
            listener.Prefixes.Add(normalizedListenUrl);
            var cancellationSource = new CancellationTokenSource();
            try
            {
                listener.Start();
                cancellationToken.ThrowIfCancellationRequested();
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
        catch (JsonException)
        {
            await WriteJsonAsync(context, HttpStatusCode.BadRequest,
                new { code = RobotActionErrorCodes.InvalidParameter, message = "Invalid JSON payload." },
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            await WriteJsonAsync(
                    context,
                    HttpStatusCode.InternalServerError,
                    new
                    {
                        code = RobotActionErrorCodes.Failed,
                        message = ex.Message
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

    private async Task DispatchAsync(HttpListenerContext context, CancellationToken cancellationToken)
    {
        var request = context.Request;
        context.Response.Headers["Cache-Control"] = "no-store";
        if (request.Headers["Origin"] is not null ||
            (_authorization is null
                ? request.RemoteEndPoint is not { } remote || !IPAddress.IsLoopback(remote.Address)
                : !CryptographicOperations.FixedTimeEquals(_authorization,
                    Encoding.UTF8.GetBytes(request.Headers["Authorization"] ?? string.Empty))))
        {
            await WriteJsonAsync(context, HttpStatusCode.Unauthorized, new { code = "Unauthorized" }, cancellationToken)
                .ConfigureAwait(false);
            return;
        }

        var pathSegments = request.Url?.AbsolutePath
            .Trim('/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            ?? [];

        if (request.HttpMethod == "GET" && IsPath(pathSegments, "api", "robot-task", "game"))
        {
            var state = await _coordinator.ObserveAsync(cancellationToken).ConfigureAwait(false);
            await WriteJsonAsync(context, HttpStatusCode.OK, state, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (request.HttpMethod == "GET" && IsPath(pathSegments, "api", "robot-task", "scripts"))
        {
            await WriteJsonAsync(context, HttpStatusCode.OK,
                new { scripts = RobotScriptAction.GetScripts() }, cancellationToken).ConfigureAwait(false);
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

    internal static byte[]? GetAuthorization(Uri address, string? token)
    {
        if (string.IsNullOrEmpty(token) && address.IsLoopback)
            return null;

        if (token is null || token.Length < 32 || token.Any(c => c < 33 || c > 126))
            throw new InvalidOperationException("Set BETTERBTD_ROBOT_TOKEN to at least 32 printable ASCII characters without spaces.");

        return Encoding.UTF8.GetBytes($"Bearer {token}");
    }

    private static string NormalizeListenUrl(string listenUrl)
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

    private sealed class RobotActionHttpRequestPayload
    {
        public string? RequestId { get; set; }

        public Dictionary<string, object?>? Parameters { get; set; }
    }
}
