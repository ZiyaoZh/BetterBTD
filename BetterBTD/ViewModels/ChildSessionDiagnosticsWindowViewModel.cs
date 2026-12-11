using System.Collections.ObjectModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using BetterBTD.Services.ChildSession;
using BetterBTD.Services.Shell.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterBTD.ViewModels;

internal sealed class ChildSessionDiagnosticItemViewModel
{
    public ChildSessionDiagnosticItemViewModel(
        ChildSessionCheckIssue issue,
        string severityLabel,
        Brush badgeBrush,
        string fixButtonText,
        IRelayCommand<ChildSessionCheckId> fixCommand)
    {
        Id = issue.Id;
        Severity = issue.Severity;
        SeverityLabel = severityLabel;
        BadgeBrush = badgeBrush;
        Title = issue.Title;
        Summary = issue.Summary;
        Detail = issue.Detail;
        CanFix = issue.CanFix;
        FixButtonText = fixButtonText;
        FixCommand = fixCommand;
    }

    public ChildSessionCheckId Id { get; }

    public ChildSessionIssueSeverity Severity { get; }

    public string SeverityLabel { get; }

    public Brush BadgeBrush { get; }

    public string Title { get; }

    public string Summary { get; }

    public string Detail { get; }

    public bool CanFix { get; }

    public string FixButtonText { get; }

    public IRelayCommand<ChildSessionCheckId> FixCommand { get; }
}

internal sealed class ChildSessionDiagnosticsWindowViewModel : ObservableObject, IDisposable
{
    private static readonly SolidColorBrush ErrorBrush = new(Color.FromRgb(196, 43, 28));
    private static readonly SolidColorBrush WarningBrush = new(Color.FromRgb(181, 118, 0));
    private static readonly SolidColorBrush PassBrush = new(Color.FromRgb(16, 124, 16));

    private readonly LocalizationService _localizationService = LocalizationService.Instance;
    private readonly Window _window;
    private IReadOnlyList<ChildSessionCheckIssue> _allIssues = [];
    private bool _isBusy;
    private bool _showAllChecks = true;
    private string _statusMessage = string.Empty;
    private string? _failureMessage;
    private bool _disposed;

    static ChildSessionDiagnosticsWindowViewModel()
    {
        ErrorBrush.Freeze();
        WarningBrush.Freeze();
        PassBrush.Freeze();
    }

    public ChildSessionDiagnosticsWindowViewModel(Window window, string? failureMessage = null)
    {
        _window = window ?? throw new ArgumentNullException(nameof(window));
        _failureMessage = failureMessage;

        RecheckCommand = new AsyncRelayCommand(RunChecksAsync, () => !IsBusy);
        FixIssueCommand = new AsyncRelayCommand<ChildSessionCheckId>(FixIssueAsync, _ => !IsBusy);
        CopySummaryCommand = new RelayCommand(CopySummary);
        CloseCommand = new RelayCommand(() => _window.Close());

        _localizationService.LanguageChanged += OnLanguageChanged;
        _ = RunChecksAsync();
    }

    public ObservableCollection<ChildSessionDiagnosticItemViewModel> VisibleItems { get; } = [];

    public IAsyncRelayCommand RecheckCommand { get; }

    public IAsyncRelayCommand<ChildSessionCheckId> FixIssueCommand { get; }

    public IRelayCommand CopySummaryCommand { get; }

    public IRelayCommand CloseCommand { get; }

    public string WindowTitle => _localizationService.T("ChildSession.Diagnostics.Title");

    public string HeaderText => _localizationService.T("ChildSession.Diagnostics.Header");

    public string SubtitleText => _localizationService.T("ChildSession.Diagnostics.Subtitle");

    public string RecheckText => _localizationService.T("ChildSession.Diagnostics.Recheck");

    public string ShowAllText => _localizationService.T("ChildSession.Diagnostics.ShowAll");

    public string CopySummaryText => _localizationService.T("ChildSession.Diagnostics.CopySummary");

    public string CloseText => _localizationService.T("ChildSession.Diagnostics.Close");

    public bool HasFailureBanner => !string.IsNullOrWhiteSpace(_failureMessage);

    public string FailureBannerText => string.IsNullOrWhiteSpace(_failureMessage)
        ? string.Empty
        : string.Format(
            CultureInfo.InvariantCulture,
            _localizationService.T("ChildSession.Diagnostics.FailureBanner"),
            _failureMessage);

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RecheckCommand.NotifyCanExecuteChanged();
                FixIssueCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool ShowAllChecks
    {
        get => _showAllChecks;
        set
        {
            if (SetProperty(ref _showAllChecks, value))
            {
                RebuildVisibleItems();
            }
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public void UpdateFailureMessage(string? failureMessage)
    {
        _failureMessage = failureMessage;
        OnPropertyChanged(nameof(HasFailureBanner));
        OnPropertyChanged(nameof(FailureBannerText));
    }

    public async Task RunChecksAsync()
    {
        if (IsBusy || _disposed)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = _localizationService.T("ChildSession.Diagnostics.Checking");
        try
        {
            _allIssues = await Task.Run(() => ChildSessionEnvironmentCheck.RunAll(includeSlowIntegrityCheck: true))
                .ConfigureAwait(true);

            var errorCount = _allIssues.Count(i => i.Severity == ChildSessionIssueSeverity.Error);
            var warningCount = _allIssues.Count(i => i.Severity == ChildSessionIssueSeverity.Warning);
            StatusMessage = errorCount == 0 && warningCount == 0
                ? _localizationService.T("ChildSession.Diagnostics.NoIssues")
                : string.Format(
                    CultureInfo.InvariantCulture,
                    _localizationService.T("ChildSession.Diagnostics.IssuesFound"),
                    errorCount,
                    warningCount);

            RebuildVisibleItems();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private async Task FixIssueAsync(ChildSessionCheckId checkId)
    {
        if (IsBusy || _disposed)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var result = await Task.Run(() => ChildSessionEnvironmentFixer.Fix(checkId)).ConfigureAwait(true);
            StatusMessage = result.Message;
        }
        finally
        {
            IsBusy = false;
        }

        await RunChecksAsync().ConfigureAwait(true);
    }

    private void CopySummary()
    {
        var summary = ChildSessionEnvironmentCheck.BuildSummary(_allIssues);
        if (!string.IsNullOrWhiteSpace(_failureMessage))
        {
            summary = FailureBannerText + Environment.NewLine + Environment.NewLine + summary;
        }

        try
        {
            Clipboard.SetText(summary);
            StatusMessage = _localizationService.T("ChildSession.Diagnostics.Copied");
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        {
            StatusMessage = ex.Message;
        }
    }

    private void RebuildVisibleItems()
    {
        VisibleItems.Clear();
        var fixText = _localizationService.T("ChildSession.Diagnostics.Fix");
        var filtered = ShowAllChecks
            ? _allIssues
            : _allIssues.Where(i => i.Severity != ChildSessionIssueSeverity.Pass).ToList();

        foreach (var issue in filtered)
        {
            var (label, brush) = issue.Severity switch
            {
                ChildSessionIssueSeverity.Error => (
                    _localizationService.T("ChildSession.Diagnostics.Severity.Error"),
                    ErrorBrush),
                ChildSessionIssueSeverity.Warning => (
                    _localizationService.T("ChildSession.Diagnostics.Severity.Warning"),
                    WarningBrush),
                _ => (
                    _localizationService.T("ChildSession.Diagnostics.Severity.Pass"),
                    PassBrush),
            };

            VisibleItems.Add(new ChildSessionDiagnosticItemViewModel(
                issue,
                label,
                brush,
                fixText,
                FixIssueCommand));
        }
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (_window.Dispatcher.CheckAccess())
        {
            RefreshLocalization();
            return;
        }

        _ = _window.Dispatcher.InvokeAsync(RefreshLocalization);
    }

    private void RefreshLocalization()
    {
        OnPropertyChanged(nameof(WindowTitle));
        OnPropertyChanged(nameof(HeaderText));
        OnPropertyChanged(nameof(SubtitleText));
        OnPropertyChanged(nameof(RecheckText));
        OnPropertyChanged(nameof(ShowAllText));
        OnPropertyChanged(nameof(CopySummaryText));
        OnPropertyChanged(nameof(CloseText));
        OnPropertyChanged(nameof(FailureBannerText));
        _ = RunChecksAsync();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _localizationService.LanguageChanged -= OnLanguageChanged;
    }
}
