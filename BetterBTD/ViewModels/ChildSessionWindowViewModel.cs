using System.Windows;
using System.Windows.Interop;
using BetterBTD.Services.ChildSession;
using BetterBTD.Services.Shell.Localization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterBTD.ViewModels;

internal sealed class ChildSessionWindowViewModel : ObservableObject, IDisposable
{
    private readonly ChildSessionService _service;
    private readonly Window _window;
    private readonly Action _toggleSmallWindowAction;
    private readonly LocalizationService _localizationService;
    private string _statusText = string.Empty;
    private bool _isSmallWindowMode;
    private bool _disposed;

    public ChildSessionWindowViewModel(
        ChildSessionService service,
        Window window,
        Action? toggleSmallWindowAction = null)
    {
        _service = service ?? throw new ArgumentNullException(nameof(service));
        _window = window ?? throw new ArgumentNullException(nameof(window));
        _toggleSmallWindowAction = toggleSmallWindowAction ?? (() => { });
        _localizationService = LocalizationService.Instance;

        ReconnectCommand = new AsyncRelayCommand(() => _service.StartAsync());
        HideCommand = new RelayCommand(_service.HideWindow);
        LogoffCommand = new AsyncRelayCommand(_service.LogoffAndHideAsync);
        ToggleMuteCommand = new RelayCommand(_service.ToggleAudioMute);
        ToggleWatchModeCommand = new RelayCommand(_service.ToggleWatchMode);
        ToggleSmallWindowCommand = new RelayCommand(ToggleSmallWindowMode);
        ToggleTopmostCommand = new RelayCommand(_service.ToggleTopmost);
        ToggleSmartSizingCommand = new RelayCommand(_service.ToggleSmartSizing);
        ToggleKeepAspectRatioCommand = new RelayCommand(_service.ToggleKeepAspectRatio);
        ToggleSendSystemShortcutsCommand = new RelayCommand(_service.ToggleSendSystemShortcutsToRemote);
        SaveCredentialCommand = new RelayCommand(SaveCredential);
        ClearCredentialCommand = new RelayCommand(ClearCredential, () => _service.HasSavedCredential);
        OpenDiagnosticsCommand = new RelayCommand(() => _service.ShowDiagnosticsWindow(_window));
        ShowDesktopCommand = new RelayCommand(_service.SendShowDesktopShortcut, () => _service.IsConnected);
        ShowTaskViewCommand = new RelayCommand(_service.SendTaskViewShortcut, () => _service.IsConnected);

        _service.StateChanged += OnStateChanged;
        _service.ConnectionFailed += OnConnectionFailed;
        _localizationService.LanguageChanged += OnLanguageChanged;
        Refresh();
    }

    public string TitleText => $"{_localizationService.T("ChildSession.Title")} | {_statusText}";

    public string ReconnectText => _localizationService.T("ChildSession.Reconnect");

    public string HideText => _localizationService.T("ChildSession.Hide");

    public string LogoffText => _localizationService.T("ChildSession.Logoff");

    public string MuteText => _service.IsAudioMuted
        ? _localizationService.T("ChildSession.Unmute")
        : _localizationService.T("ChildSession.Mute");

    public string WatchModeText => _service.WatchModeEnabled
        ? _localizationService.T("ChildSession.Action.WatchModeOn")
        : _localizationService.T("ChildSession.Action.WatchMode");

    public bool IsWatchModeEnabled => _service.WatchModeEnabled;

    public string SmallWindowText => _isSmallWindowMode
        ? _localizationService.T("ChildSession.Action.NormalWindow")
        : _localizationService.T("ChildSession.Action.SmallWindow");

    public string TopmostText => _localizationService.T("ChildSession.Action.Topmost");

    public bool IsTopmostEnabled => _service.TopmostEnabled;

    public string SmartSizingText => _service.SmartSizingEnabled
        ? _localizationService.T("ChildSession.Action.SmartSizing")
        : _localizationService.T("ChildSession.Action.OneToOne");

    public bool IsSmartSizingEnabled => _service.SmartSizingEnabled;

    public string KeepAspectRatioText => _localizationService.T("ChildSession.Action.KeepAspectRatio");

    public bool IsKeepAspectRatio => _service.KeepAspectRatio;

    public string ShortcutsTargetText => _service.SendSystemShortcutsToRemote
        ? _localizationService.T("ChildSession.Action.ShortcutsRemote")
        : _localizationService.T("ChildSession.Action.ShortcutsLocal");

    public bool IsSendSystemShortcutsToRemote => _service.SendSystemShortcutsToRemote;

    public string SaveCredentialText => _localizationService.T("ChildSession.Action.SaveCredential");

    public string ClearCredentialText => _localizationService.T("ChildSession.Action.ClearCredential");

    public bool HasSavedCredential => _service.HasSavedCredential;

    public string DiagnosticsText => _localizationService.T("ChildSession.Action.Diagnostics");

    public string MoreText => _localizationService.T("ChildSession.Action.More");

    public string ShowDesktopText => _localizationService.T("ChildSession.Action.ShowDesktop");

    public string ShowTaskViewText => _localizationService.T("ChildSession.Action.TaskView");

    public IAsyncRelayCommand ReconnectCommand { get; }

    public IRelayCommand HideCommand { get; }

    public IAsyncRelayCommand LogoffCommand { get; }

    public IRelayCommand ToggleMuteCommand { get; }

    public IRelayCommand ToggleWatchModeCommand { get; }

    public IRelayCommand ToggleSmallWindowCommand { get; }

    public IRelayCommand ToggleTopmostCommand { get; }

    public IRelayCommand ToggleSmartSizingCommand { get; }

    public IRelayCommand ToggleKeepAspectRatioCommand { get; }

    public IRelayCommand ToggleSendSystemShortcutsCommand { get; }

    public IRelayCommand SaveCredentialCommand { get; }

    public IRelayCommand ClearCredentialCommand { get; }

    public IRelayCommand OpenDiagnosticsCommand { get; }

    public IRelayCommand ShowDesktopCommand { get; }

    public IRelayCommand ShowTaskViewCommand { get; }

    public void SetSmallWindowModeState(bool isSmallWindow)
    {
        if (_isSmallWindowMode != isSmallWindow)
        {
            _isSmallWindowMode = isSmallWindow;
            OnPropertyChanged(nameof(SmallWindowText));
        }
    }

    private void ToggleSmallWindowMode()
    {
        _toggleSmallWindowAction();
    }

    private void SaveCredential()
    {
        var handle = new WindowInteropHelper(_window).Handle;
        _ = _service.PromptAndSaveCredential(handle, out _);
    }

    private void ClearCredential()
    {
        _ = _service.ClearSavedCredential(out _);
    }

    private void OnConnectionFailed(object? sender, ChildSessionConnectionFailedEventArgs e)
    {
        if (_disposed)
        {
            return;
        }

        if (_window.Dispatcher.CheckAccess())
        {
            HandleConnectionFailed(e);
            return;
        }

        _ = _window.Dispatcher.InvokeAsync(() => HandleConnectionFailed(e));
    }

    private void HandleConnectionFailed(ChildSessionConnectionFailedEventArgs e)
    {
        if (_disposed || !_window.IsVisible)
        {
            return;
        }

        if (e.CredentialRejected)
        {
            _ = AppDialogService.Instance.Show(new AppDialogRequest
            {
                Title = _localizationService.T("ChildSession.Title"),
                Message = _localizationService.T("ChildSession.Status.CredentialRejected"),
                Guidance = _localizationService.T("Error.ChildSession.OperationFailed.Guidance"),
                Severity = AppDialogSeverity.Warning,
                PrimaryButtonText = _localizationService.T("Dialog.Ok"),
                Owner = _window
            });
            return;
        }

        var result = AppDialogService.Instance.Show(new AppDialogRequest
        {
            Title = _localizationService.T("ChildSession.Title"),
            Message = _localizationService.T("Error.ChildSession.OperationFailed.Message"),
            Guidance = _localizationService.T("ChildSession.Diagnostics.OpenPrompt"),
            TechnicalDetails = e.Message,
            Severity = AppDialogSeverity.Error,
            PrimaryButtonText = _localizationService.T("Dialog.Action.OpenDiagnostics"),
            CloseButtonText = _localizationService.T("Dialog.Close"),
            Owner = _window
        });
        if (result == AppDialogResult.Primary)
        {
            _service.ShowDiagnosticsWindow(_window, e.Message);
        }
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        if (_window.Dispatcher.CheckAccess())
        {
            Refresh();
            return;
        }

        _ = _window.Dispatcher.InvokeAsync(Refresh);
    }

    private void OnLanguageChanged(object? sender, EventArgs e)
    {
        if (_window.Dispatcher.CheckAccess())
        {
            Refresh();
            return;
        }

        _ = _window.Dispatcher.InvokeAsync(Refresh);
    }

    private void Refresh()
    {
        _statusText = _service.StatusText;
        OnPropertyChanged(nameof(TitleText));
        OnPropertyChanged(nameof(ReconnectText));
        OnPropertyChanged(nameof(HideText));
        OnPropertyChanged(nameof(LogoffText));
        OnPropertyChanged(nameof(MuteText));
        OnPropertyChanged(nameof(WatchModeText));
        OnPropertyChanged(nameof(IsWatchModeEnabled));
        OnPropertyChanged(nameof(SmallWindowText));
        OnPropertyChanged(nameof(TopmostText));
        OnPropertyChanged(nameof(IsTopmostEnabled));
        OnPropertyChanged(nameof(SmartSizingText));
        OnPropertyChanged(nameof(IsSmartSizingEnabled));
        OnPropertyChanged(nameof(KeepAspectRatioText));
        OnPropertyChanged(nameof(IsKeepAspectRatio));
        OnPropertyChanged(nameof(ShortcutsTargetText));
        OnPropertyChanged(nameof(IsSendSystemShortcutsToRemote));
        OnPropertyChanged(nameof(SaveCredentialText));
        OnPropertyChanged(nameof(ClearCredentialText));
        OnPropertyChanged(nameof(HasSavedCredential));
        OnPropertyChanged(nameof(DiagnosticsText));
        OnPropertyChanged(nameof(MoreText));
        OnPropertyChanged(nameof(ShowDesktopText));
        OnPropertyChanged(nameof(ShowTaskViewText));
        ClearCredentialCommand.NotifyCanExecuteChanged();
        ShowDesktopCommand.NotifyCanExecuteChanged();
        ShowTaskViewCommand.NotifyCanExecuteChanged();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _service.StateChanged -= OnStateChanged;
        _service.ConnectionFailed -= OnConnectionFailed;
        _localizationService.LanguageChanged -= OnLanguageChanged;
    }
}
