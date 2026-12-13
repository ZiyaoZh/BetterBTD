using System.Windows;
using BetterBTD.Views.Windows;

namespace BetterBTD.Services.Shared;

public enum AppDialogResult
{
    Primary,
    Secondary,
    Close
}

public enum AppDialogSeverity
{
    Info,
    Warning,
    Error
}

public sealed class AppDialogRequest
{
    public string Title { get; init; } = string.Empty;

    public string Message { get; init; } = string.Empty;

    public AppDialogSeverity Severity { get; init; } = AppDialogSeverity.Info;

    public string? GuidanceTitle { get; init; }

    public string? Guidance { get; init; }

    public string? MarkdownTitle { get; init; }

    public string? MarkdownContent { get; init; }

    public string? TechnicalDetailsTitle { get; init; }

    public string? TechnicalDetails { get; init; }

    public string? CopyTechnicalDetailsText { get; init; }

    public string? SelectableTextLabel { get; init; }

    public string? SelectableText { get; init; }

    public string PrimaryButtonText { get; init; } = string.Empty;

    public string? SecondaryButtonText { get; init; }

    public string? CloseButtonText { get; init; }

    public Window? Owner { get; init; }
}

public sealed class AppDialogService
{
    private static readonly Lazy<AppDialogService> InstanceHolder = new(() => new AppDialogService());

    private AppDialogService()
    {
    }

    public static AppDialogService Instance => InstanceHolder.Value;

    public AppDialogResult Show(AppDialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is not null && !dispatcher.CheckAccess())
        {
            return dispatcher.Invoke(() => ShowOnUiThread(request));
        }

        return ShowOnUiThread(request);
    }

    private static AppDialogResult ShowOnUiThread(AppDialogRequest request)
    {
        var dialog = new AppDialogWindow(request);
        var owner = request.Owner ?? GetActiveWindow();
        if (owner is not null && owner != dialog && owner.IsLoaded)
        {
            dialog.Owner = owner;
        }

        _ = dialog.ShowDialog();
        return dialog.Result;
    }

    private static Window? GetActiveWindow()
    {
        var activeWindow = Application.Current?.Windows
            .OfType<Window>()
            .FirstOrDefault(window => window.IsActive);
        return activeWindow ?? Application.Current?.MainWindow;
    }
}

