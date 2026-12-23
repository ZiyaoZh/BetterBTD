using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Windows;
using BetterBTD.Core.ScriptExecution;
using BetterBTD.Models.AutoTasks;
using BetterBTD.Services.Shell.Localization;

namespace BetterBTD.Services.Shared;

public enum ErrorDialogActionKind
{
    None,
    OpenSettings,
    OpenStartPage,
    ManualPickWindow,
    OpenTaskScriptConfig,
    OpenDesktopCloneDiagnostics
}

public sealed record UserFacingError(
    string Message,
    string? Guidance,
    string? TechnicalDetails,
    AppDialogSeverity Severity = AppDialogSeverity.Error,
    ErrorDialogActionKind SuggestedAction = ErrorDialogActionKind.None,
    string? SuggestedActionText = null);

public sealed class UserFacingErrorService
{
    private static readonly Lazy<UserFacingErrorService> InstanceHolder =
        new(() => new UserFacingErrorService(LocalizationService.Instance));

    private readonly LocalizationService _localizationService;

    public UserFacingErrorService(LocalizationService localizationService)
    {
        _localizationService = localizationService ?? throw new ArgumentNullException(nameof(localizationService));
    }

    public static UserFacingErrorService Instance => InstanceHolder.Value;

    public UserFacingError TranslateException(
        Exception exception,
        string? fallbackMessageKey = null,
        string? fallbackGuidanceKey = null,
        AppDialogSeverity severity = AppDialogSeverity.Error)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var technicalDetails = FormatTechnicalDetails(exception);

        if (exception is ScriptExecutionException || exception.Data["LocalizationKey"] is string)
        {
            var scriptMessage = _localizationService.FormatScriptError(exception);
            var guidance = ResolveOptionalText(fallbackGuidanceKey) ?? _localizationService.T("Error.Unexpected.Guidance");
            return new UserFacingError(scriptMessage, guidance, technicalDetails, severity);
        }

        var baseException = exception.GetBaseException();
        var knownDomainError = TryTranslateKnownDomainMessage(baseException.Message, technicalDetails, severity);
        if (knownDomainError is not null)
        {
            return knownDomainError;
        }

        if (!ReferenceEquals(baseException, exception))
        {
            knownDomainError = TryTranslateKnownDomainMessage(exception.Message, technicalDetails, severity);
            if (knownDomainError is not null)
            {
                return knownDomainError;
            }
        }

        var mappedByType = baseException switch
        {
            FileNotFoundException or DirectoryNotFoundException => BuildFromBaseKey("Error.FileNotFound", technicalDetails, severity),
            UnauthorizedAccessException => BuildFromBaseKey("Error.AccessDenied", technicalDetails, severity),
            IOException => BuildFromBaseKey("Error.IoFailure", technicalDetails, severity),
            JsonException or InvalidDataException or FormatException => BuildFromBaseKey("Error.InvalidFormat", technicalDetails, severity),
            HttpRequestException or TaskCanceledException or TimeoutException => BuildFromBaseKey("Error.NetworkFailure", technicalDetails, severity),
            HttpListenerException { ErrorCode: 5 } => BuildFromBaseKey("Error.RobotControl.ListenAccessDenied", technicalDetails, severity),
            Win32Exception => BuildFromBaseKey("Error.Win32Failure", technicalDetails, severity),
            _ => null
        };

        if (mappedByType is not null)
        {
            return mappedByType;
        }

        var message = ResolveOptionalText(fallbackMessageKey) ?? _localizationService.T("Error.Unexpected.Message");
        var fallbackGuidance = ResolveOptionalText(fallbackGuidanceKey) ?? _localizationService.T("Error.Unexpected.Guidance");
        return new UserFacingError(message, fallbackGuidance, technicalDetails, severity);
    }

    public UserFacingError TranslateAutoTaskFailure(
        AutoTaskFailureDetails? failure,
        Exception? exception)
    {
        var technicalDetails = FormatAutoTaskTechnicalDetails(failure, exception);

        if (failure?.ScriptFailure is not null && string.IsNullOrWhiteSpace(failure.MessageKey))
        {
            var scriptMessage = _localizationService.FormatScriptFailure(failure.ScriptFailure);
            return new UserFacingError(
                scriptMessage,
                _localizationService.T("Error.AutoTask.Generic.Guidance"),
                technicalDetails,
                AppDialogSeverity.Error);
        }

        if (!string.IsNullOrWhiteSpace(failure?.MessageKey))
        {
            var baseKey = NormalizeErrorBaseKey(failure.MessageKey);
            var messageKey = $"{baseKey}.Message";
            var guidanceKey = $"{baseKey}.Guidance";
            var message = FormatLocalizedTemplate(messageKey, failure.MessageArguments);
            var guidance = ResolveOptionalText(guidanceKey) ?? _localizationService.T("Error.AutoTask.Generic.Guidance");
            var action = ResolveSuggestedActionForKey(baseKey);
            return new UserFacingError(
                message,
                guidance,
                technicalDetails,
                AppDialogSeverity.Error,
                action,
                GetActionText(action));
        }

        if (exception is not null)
        {
            return TranslateException(
                exception,
                "Error.AutoTask.Generic.Message",
                "Error.AutoTask.Generic.Guidance");
        }

        if (!string.IsNullOrWhiteSpace(failure?.Message))
        {
            var known = TryTranslateKnownDomainMessage(failure.Message, technicalDetails, AppDialogSeverity.Error);
            if (known is not null)
            {
                return known;
            }
        }

        return new UserFacingError(
            _localizationService.T("Error.AutoTask.Generic.Message"),
            _localizationService.T("Error.AutoTask.Generic.Guidance"),
            technicalDetails,
            AppDialogSeverity.Error);
    }

    public AppDialogRequest BuildDialogRequest(
        string title,
        UserFacingError error,
        bool allowSuggestedAction = false,
        string? primaryButtonText = null,
        string? closeButtonText = null,
        Window? owner = null,
        string? selectableTextLabel = null,
        string? selectableText = null)
    {
        ArgumentNullException.ThrowIfNull(error);

        var useSuggestedAction = allowSuggestedAction
            && error.SuggestedAction != ErrorDialogActionKind.None
            && !string.IsNullOrWhiteSpace(error.SuggestedActionText);

        var resolvedPrimary = useSuggestedAction
            ? error.SuggestedActionText!
            : string.IsNullOrWhiteSpace(primaryButtonText)
                ? _localizationService.T("Dialog.Ok")
                : primaryButtonText;

        var resolvedClose = useSuggestedAction
            ? string.IsNullOrWhiteSpace(closeButtonText)
                ? _localizationService.T("Dialog.Close")
                : closeButtonText
            : closeButtonText;

        return new AppDialogRequest
        {
            Title = title,
            Message = error.Message,
            Severity = error.Severity,
            Guidance = error.Guidance,
            TechnicalDetails = error.TechnicalDetails,
            SelectableTextLabel = selectableTextLabel,
            SelectableText = selectableText,
            PrimaryButtonText = resolvedPrimary,
            CloseButtonText = resolvedClose,
            Owner = owner
        };
    }

    public string? GetActionText(ErrorDialogActionKind actionKind)
    {
        return actionKind switch
        {
            ErrorDialogActionKind.OpenSettings => _localizationService.T("Dialog.Action.OpenSettings"),
            ErrorDialogActionKind.OpenStartPage => _localizationService.T("Dialog.Action.OpenStartPage"),
            ErrorDialogActionKind.ManualPickWindow => _localizationService.T("Dialog.Action.PickWindow"),
            ErrorDialogActionKind.OpenTaskScriptConfig => _localizationService.T("Dialog.Action.OpenScriptConfig"),
            ErrorDialogActionKind.OpenDesktopCloneDiagnostics => _localizationService.T("Dialog.Action.OpenDiagnostics"),
            _ => null
        };
    }

    private UserFacingError? TryTranslateKnownDomainMessage(
        string? rawMessage,
        string? technicalDetails,
        AppDialogSeverity severity)
    {
        if (string.IsNullOrWhiteSpace(rawMessage))
        {
            return null;
        }

        if (ContainsIgnoreCase(rawMessage, "Interception driver is not available"))
        {
            return BuildFromBaseKey("Error.Input.InterceptionUnavailable", technicalDetails, severity, ErrorDialogActionKind.OpenSettings);
        }

        if (ContainsIgnoreCase(rawMessage, "Game capture is not running")
            || ContainsIgnoreCase(rawMessage, "Game capture has no fresh frame"))
        {
            return BuildFromBaseKey("Error.Capture.NotRunning", technicalDetails, severity, ErrorDialogActionKind.OpenStartPage);
        }

        if (ContainsIgnoreCase(rawMessage, "target window handle is not available"))
        {
            return BuildFromBaseKey("Error.Capture.TargetHandleInvalid", technicalDetails, severity, ErrorDialogActionKind.ManualPickWindow);
        }

        if (ContainsIgnoreCase(rawMessage, "Another auto task already owns game input")
            || ContainsIgnoreCase(rawMessage, "Another auto task is already running"))
        {
            return BuildFromBaseKey("Error.AutoTask.AlreadyRunning", technicalDetails, AppDialogSeverity.Warning);
        }

        if (ContainsIgnoreCase(rawMessage, "Navigation observation stream ended unexpectedly"))
        {
            return BuildFromBaseKey("Error.AutoTask.ObservationEnded", technicalDetails, severity, ErrorDialogActionKind.OpenStartPage);
        }

        if (ContainsIgnoreCase(rawMessage, "No auto-task strategy is registered"))
        {
            return BuildFromBaseKey("Error.AutoTask.StrategyNotRegistered", technicalDetails, severity);
        }

        if (ContainsIgnoreCase(rawMessage, "objective advancement has not been implemented yet"))
        {
            return BuildFromBaseKey("Error.AutoTask.UnsupportedObjective", technicalDetails, AppDialogSeverity.Warning);
        }

        if (ContainsIgnoreCase(rawMessage, "No black border slots matched")
            || ContainsIgnoreCase(rawMessage, "No collection slot bindings were found")
            || ContainsIgnoreCase(rawMessage, "No gold balloon slot bindings were found"))
        {
            return BuildFromBaseKey("Error.Library.NoBindingsToExport", technicalDetails, AppDialogSeverity.Warning);
        }

        if (ContainsIgnoreCase(rawMessage, "A map must be selected for single-map subscription export"))
        {
            return BuildFromBaseKey("Error.Library.BlackBorderMapRequired", technicalDetails, AppDialogSeverity.Warning);
        }

        if (ContainsIgnoreCase(rawMessage, "Managed script slot"))
        {
            return BuildFromBaseKey("Error.Library.SlotNotFound", technicalDetails, severity);
        }

        if (ContainsIgnoreCase(rawMessage, "Access denied when binding"))
        {
            return BuildFromBaseKey("Error.RobotControl.ListenAccessDenied", technicalDetails, severity);
        }

        if (ContainsIgnoreCase(rawMessage, "Managed script asset")
            || ContainsIgnoreCase(rawMessage, "Script file was not found")
            || ContainsIgnoreCase(rawMessage, "Script document was not found")
            || ContainsIgnoreCase(rawMessage, "Legacy script"))
        {
            return BuildFromBaseKey("Error.Library.ScriptNotFound", technicalDetails, severity);
        }

        return null;
    }

    private UserFacingError BuildFromBaseKey(
        string baseKey,
        string? technicalDetails,
        AppDialogSeverity severity,
        ErrorDialogActionKind suggestedAction = ErrorDialogActionKind.None)
    {
        return new UserFacingError(
            _localizationService.T($"{baseKey}.Message"),
            ResolveOptionalText($"{baseKey}.Guidance"),
            technicalDetails,
            severity,
            suggestedAction,
            GetActionText(suggestedAction));
    }

    private string FormatLocalizedTemplate(string key, object?[] arguments)
    {
        if (!_localizationService.TryGet(key, out var template))
        {
            return _localizationService.T("Error.AutoTask.Generic.Message");
        }

        if (arguments.Length == 0)
        {
            return template;
        }

        try
        {
            return string.Format(CultureInfo.GetCultureInfo(_localizationService.LanguageCode), template, arguments);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    private string? ResolveOptionalText(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return null;
        }

        return _localizationService.TryGet(key, out var text) ? text : null;
    }

    private static ErrorDialogActionKind ResolveSuggestedActionForKey(string baseKey)
    {
        return baseKey switch
        {
            "Error.AutoTask.LoopStage.ScriptNotConfigured" or
            "Error.AutoTask.Collection.ScriptNotBound" or
            "Error.AutoTask.Collection.InvalidScript" or
            "Error.AutoTask.GoldBalloon.ScriptNotBound" or
            "Error.AutoTask.Race.ScriptNotConfigured" or
            "Error.AutoTask.Odyssey.InsufficientScripts" => ErrorDialogActionKind.OpenTaskScriptConfig,
            "Error.Capture.NotRunning" or
            "Error.AutoTask.ObservationEnded" => ErrorDialogActionKind.OpenStartPage,
            "Error.Input.InterceptionUnavailable" => ErrorDialogActionKind.OpenSettings,
            _ => ErrorDialogActionKind.None
        };
    }

    private static string NormalizeErrorBaseKey(string key)
    {
        const string suffix = ".Message";
        return key.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
            ? key[..^suffix.Length]
            : key;
    }

    private static string? FormatTechnicalDetails(Exception exception)
    {
        var lines = new List<string>();
        var baseException = exception.GetBaseException();
        lines.Add($"{baseException.GetType().Name}: {baseException.Message}");

        if (!ReferenceEquals(baseException, exception)
            && !string.Equals(exception.Message, baseException.Message, StringComparison.Ordinal))
        {
            lines.Add($"Outer ({exception.GetType().Name}): {exception.Message}");
        }

        if (baseException is Win32Exception win32)
        {
            lines.Add($"Win32ErrorCode: {win32.NativeErrorCode}");
        }

        return string.Join(Environment.NewLine, lines);
    }

    private static string? FormatAutoTaskTechnicalDetails(
        AutoTaskFailureDetails? failure,
        Exception? exception)
    {
        var sb = new StringBuilder();
        if (failure is not null)
        {
            if (!string.IsNullOrWhiteSpace(failure.Message))
            {
                sb.AppendLine(failure.Message);
            }

            sb.AppendLine($"Phase: {failure.Phase}");
            sb.AppendLine($"UiState: {failure.UiState}");
            if (!string.IsNullOrWhiteSpace(failure.Checkpoint))
            {
                sb.AppendLine($"Checkpoint: {failure.Checkpoint}");
            }

            if (failure.Attempt > 0)
            {
                sb.AppendLine($"Attempt: {failure.Attempt}");
            }
        }

        if (exception is not null)
        {
            var exDetails = FormatTechnicalDetails(exception);
            if (!string.IsNullOrWhiteSpace(exDetails))
            {
                sb.AppendLine(exDetails);
            }
        }

        var result = sb.ToString().Trim();
        return string.IsNullOrWhiteSpace(result) ? null : result;
    }

    private static bool ContainsIgnoreCase(string source, string value)
    {
        return source.Contains(value, StringComparison.OrdinalIgnoreCase);
    }
}
