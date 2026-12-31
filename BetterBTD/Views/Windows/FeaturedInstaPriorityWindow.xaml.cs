using System;
using BetterBTD.ViewModels;
using Wpf.Ui.Controls;

namespace BetterBTD.Views.Windows;

public partial class FeaturedInstaPriorityWindow : FluentWindow
{
    public FeaturedInstaPriorityWindow(FeaturedInstaPriorityWindowViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);

        InitializeComponent();
        DataContext = viewModel;
    }
}
