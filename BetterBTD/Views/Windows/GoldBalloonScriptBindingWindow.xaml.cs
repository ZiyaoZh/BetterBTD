using System.ComponentModel;
using BetterBTD.ViewModels;
using Wpf.Ui.Controls;

namespace BetterBTD.Views.Windows;

public partial class GoldBalloonScriptBindingWindow : FluentWindow
{
    public GoldBalloonScriptBindingWindow(GoldBalloonScriptBindingWindowViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        InitializeComponent();
        DataContext = viewModel;
        Activated += OnActivated;
        Closing += OnClosing;
        Closed += OnClosed;
    }

    private void OnActivated(object? sender, EventArgs e)
    {
        if (DataContext is GoldBalloonScriptBindingWindowViewModel viewModel)
        {
            viewModel.RefreshWritableState();
        }
    }

    private void OnClosing(object? sender, CancelEventArgs e)
    {
        if (DataContext is GoldBalloonScriptBindingWindowViewModel viewModel && !viewModel.ConfirmClose())
        {
            e.Cancel = true;
        }
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        Closing -= OnClosing;
        Closed -= OnClosed;
        Activated -= OnActivated;
        if (DataContext is IDisposable disposable)
        {
            disposable.Dispose();
        }
    }
}
