using System.Diagnostics;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace BetterBTD.Services.Diagnostics;

public sealed class UnhandledExceptionReportingCoordinator : IDisposable
{
    private static readonly TimeSpan SynchronousCrashUploadTimeout = TimeSpan.FromSeconds(2.5);

    private readonly IErrorLogUploadService _uploadService;
    private readonly TimeProvider _timeProvider;
    private readonly ConditionalWeakTable<Exception, object> _reportedExceptions = new();
    private readonly object _dedupSyncRoot = new();
    private Application? _attachedApplication;
    private bool _isAttached;
    private bool _disposed;

    public UnhandledExceptionReportingCoordinator(
        IErrorLogUploadService? uploadService = null,
        TimeProvider? timeProvider = null)
    {
        _uploadService = uploadService ?? TencentClsErrorLogUploadService.Instance;
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public void Attach(Application application)
    {
        ArgumentNullException.ThrowIfNull(application);
        if (_disposed || _isAttached)
        {
            return;
        }

        _attachedApplication = application;
        _attachedApplication.DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        _isAttached = true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!_isAttached)
        {
            return;
        }

        if (_attachedApplication is not null)
        {
            _attachedApplication.DispatcherUnhandledException -= OnDispatcherUnhandledException;
            _attachedApplication = null;
        }

        AppDomain.CurrentDomain.UnhandledException -= OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        _isAttached = false;
    }

    internal bool ReportException(
        string handlerName,
        Exception exception,
        bool isTerminating,
        bool waitSynchronously)
    {
        ArgumentNullException.ThrowIfNull(exception);

        if (!TryMarkReported(exception))
        {
            return false;
        }

        var occurredAt = _timeProvider.GetUtcNow();
        var baseException = exception.GetBaseException();
        var exceptionType = baseException.GetType().FullName ?? baseException.GetType().Name;
        var targetSite = baseException.TargetSite is { } site
            ? $"{site.DeclaringType?.FullName}.{site.Name}"
            : string.Empty;

        var builder = new StringBuilder();
        builder.Append("OccurredAtUtc: ").AppendLine(occurredAt.ToString("O", CultureInfo.InvariantCulture));
        builder.Append("Handler: ").AppendLine(handlerName);
        builder.Append("IsTerminating: ").AppendLine(isTerminating ? "true" : "false");
        builder.Append("ExceptionType: ").AppendLine(exceptionType);
        if (!string.IsNullOrWhiteSpace(targetSite))
        {
            builder.Append("TargetSite: ").AppendLine(targetSite);
        }

        builder.AppendLine();
        builder.AppendLine(exception.ToString());

        var metadata = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["exception_handler"] = handlerName,
            ["exception_type"] = exceptionType,
            ["is_terminating"] = isTerminating ? "true" : "false"
        };
        if (!string.IsNullOrWhiteSpace(targetSite))
        {
            metadata["target_site"] = targetSite;
        }

        var request = new ErrorLogUploadRequest
        {
            Source = ErrorLogUploadSource.UnhandledException,
            OccurredAt = occurredAt,
            FingerprintKey = $"unhandled|{handlerName}|{exceptionType}|{targetSite}",
            Message = baseException.Message,
            LogText = builder.ToString(),
            ObservationImagePath = null,
            Metadata = metadata
        };

        if (waitSynchronously)
        {
            try
            {
                using var cts = new CancellationTokenSource(SynchronousCrashUploadTimeout);
                _uploadService.UploadAsync(request, cts.Token).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Synchronous unhandled-exception upload failed: {ex.Message}");
            }
        }
        else
        {
            _uploadService.QueueUpload(request);
        }

        return true;
    }

    private bool TryMarkReported(Exception exception)
    {
        lock (_dedupSyncRoot)
        {
            if (_reportedExceptions.TryGetValue(exception, out _))
            {
                return false;
            }

            _reportedExceptions.Add(exception, new object());
            return true;
        }
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        ReportException("DispatcherUnhandledException", e.Exception, isTerminating: true, waitSynchronously: true);
    }

    private void OnAppDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is Exception exception)
        {
            ReportException("AppDomainUnhandledException", exception, e.IsTerminating, waitSynchronously: e.IsTerminating);
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        ReportException("UnobservedTaskException", e.Exception, isTerminating: false, waitSynchronously: false);
    }
}
