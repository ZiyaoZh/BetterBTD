using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Wpf.Ui.Controls;

namespace BetterBTD.Views.Windows;

public partial class ScriptNamePromptWindow : FluentWindow
{
    public ScriptNamePromptWindow(
        string title,
        string hintText,
        string nameLabelText,
        string defaultName,
        string confirmButtonText,
        string cancelButtonText)
    {
        InitializeComponent();
        Title = title;
        WindowTitleBar.Title = title;
        HintTextBlock.Text = hintText;
        NameLabelTextBlock.Text = nameLabelText;
        ScriptNameTextBox.Text = defaultName ?? string.Empty;
        ConfirmButton.Content = confirmButtonText;
        CancelButton.Content = cancelButtonText;
        UpdateConfirmButtonState();
        Loaded += OnWindowLoaded;
    }

    public string ScriptName => ScriptNameTextBox.Text.Trim();

    private void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        ScriptNameTextBox.Focus();
        ScriptNameTextBox.SelectAll();
    }

    private void OnScriptNameTextChanged(object sender, TextChangedEventArgs e)
    {
        UpdateConfirmButtonState();
    }

    private void UpdateConfirmButtonState()
    {
        ConfirmButton.IsEnabled = !string.IsNullOrWhiteSpace(ScriptNameTextBox.Text);
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(ScriptNameTextBox.Text))
        {
            return;
        }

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
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && !string.IsNullOrWhiteSpace(ScriptNameTextBox.Text))
        {
            DialogResult = true;
            Close();
            e.Handled = true;
        }
    }
}
