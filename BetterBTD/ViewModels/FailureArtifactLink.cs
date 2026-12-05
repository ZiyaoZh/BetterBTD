using System.ComponentModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace BetterBTD.ViewModels;

public sealed class FailureArtifactLink : ObservableObject
{
    private string? _directory;

    public string? DirectoryPath
    {
        get => _directory;
        internal set
        {
            if (SetProperty(ref _directory, value))
                OnPropertyChanged(nameof(IsVisible));
        }
    }

    public bool IsVisible => DirectoryPath is not null;
    public string Label => LocalizationService.Instance.T("Runtime.OpenFailureDirectory");
    public IRelayCommand OpenCommand { get; }

    public FailureArtifactLink() => OpenCommand = new RelayCommand(Open);

    private void Open()
    {
        if (DirectoryPath is not { } path)
            return;

        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception ex)
        {
            System.Windows.MessageBox.Show(ex.Message, Label);
        }
    }
}
