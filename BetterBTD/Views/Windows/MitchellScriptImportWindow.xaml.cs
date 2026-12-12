using System.Windows;
using System.Windows.Input;
using Wpf.Ui.Controls;

namespace BetterBTD.Views.Windows;

public partial class MitchellScriptImportWindow : FluentWindow
{
    public MitchellScriptImportWindow(
        string title,
        string hintText,
        string importButtonText,
        string cancelButtonText)
    {
        InitializeComponent();
        Title = title;
        WindowTitleBar.Title = title;
        HintTextBlock.Text = hintText;
        ImportButton.Content = importButtonText;
        CancelButton.Content = cancelButtonText;
        Loaded += OnWindowLoaded;
    }

    public string ScriptText => ScriptTextBox.Text;

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        ScriptTextBox.Focus();
    }

    private void OnImportClick(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            Close();
        }
    }
}
