using System.Windows;
using BetterBTD.ViewModels;
using Wpf.Ui.Controls;

namespace BetterBTD.Views.Windows;

public partial class ChildSessionDiagnosticsWindow : FluentWindow
{
    private readonly ChildSessionDiagnosticsWindowViewModel _viewModel;

    internal ChildSessionDiagnosticsWindow(string? failureMessage = null)
    {
        InitializeComponent();
        DataContext = _viewModel = new ChildSessionDiagnosticsWindowViewModel(this, failureMessage);
    }

    internal void UpdateFailureMessage(string? failureMessage)
    {
        _viewModel.UpdateFailureMessage(failureMessage);
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        _viewModel.Dispose();
    }
}
