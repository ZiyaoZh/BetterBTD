using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using BetterBTD.Services.Shared;
using BetterBTD.Services.Shell.Localization;
using BetterBTD.Views.Controls;
using Wpf.Ui.Controls;

namespace BetterBTD.Views.Windows;

public partial class AppDialogWindow : FluentWindow
{
    private readonly string? _technicalDetails;
    private readonly string _copiedButtonText;

    public AppDialogResult Result { get; private set; } = AppDialogResult.Close;

    public AppDialogWindow(AppDialogRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        InitializeComponent();

        var localization = LocalizationService.Instance;
        _technicalDetails = string.IsNullOrWhiteSpace(request.TechnicalDetails)
            ? null
            : request.TechnicalDetails.Trim();
        _copiedButtonText = localization.T("Dialog.TechnicalDetails.Copied");

        Title = request.Title;
        DialogTitleBar.Title = request.Title;
        ApplySeverity(request.Severity);

        var showMessage = !string.IsNullOrWhiteSpace(request.Message);
        MessageTextBlock.Visibility = showMessage ? Visibility.Visible : Visibility.Collapsed;
        MessageTextBlock.Text = request.Message;

        var showMarkdown = !string.IsNullOrWhiteSpace(request.MarkdownContent);
        MarkdownBorder.Visibility = showMarkdown ? Visibility.Visible : Visibility.Collapsed;
        if (showMarkdown)
        {
            MarkdownBorder.Margin = showMessage ? new Thickness(0, 14, 0, 0) : new Thickness(0);
            var showMarkdownTitle = !string.IsNullOrWhiteSpace(request.MarkdownTitle);
            MarkdownTitleTextBlock.Visibility = showMarkdownTitle ? Visibility.Visible : Visibility.Collapsed;
            MarkdownTitleTextBlock.Text = request.MarkdownTitle;
            MarkdownRichTextBox.Document = MarkdownFlowDocumentBuilder.Build(request.MarkdownContent);
        }

        var showGuidance = !string.IsNullOrWhiteSpace(request.Guidance);
        GuidanceBorder.Visibility = showGuidance ? Visibility.Visible : Visibility.Collapsed;
        if (showGuidance)
        {
            GuidanceTitleTextBlock.Text = string.IsNullOrWhiteSpace(request.GuidanceTitle)
                ? localization.T("Dialog.Guidance.Title")
                : request.GuidanceTitle;
            GuidanceTextBlock.Text = request.Guidance;
        }

        SelectableTextLabelBlock.Text = request.SelectableTextLabel;
        SelectableTextBox.Text = request.SelectableText;

        var showTechnicalDetails = !string.IsNullOrWhiteSpace(_technicalDetails);
        TechnicalDetailsExpander.Visibility = showTechnicalDetails ? Visibility.Visible : Visibility.Collapsed;
        if (showTechnicalDetails)
        {
            TechnicalDetailsExpander.Header = string.IsNullOrWhiteSpace(request.TechnicalDetailsTitle)
                ? localization.T("Dialog.TechnicalDetails.Title")
                : request.TechnicalDetailsTitle;
            TechnicalDetailsTextBox.Text = _technicalDetails;
            CopyTechnicalDetailsButton.Content = string.IsNullOrWhiteSpace(request.CopyTechnicalDetailsText)
                ? localization.T("Dialog.TechnicalDetails.Copy")
                : request.CopyTechnicalDetailsText;
        }

        PrimaryButtonControl.Content = string.IsNullOrWhiteSpace(request.PrimaryButtonText)
            ? localization.T("Dialog.Ok")
            : request.PrimaryButtonText;
        SecondaryButtonControl.Content = request.SecondaryButtonText;
        CloseButtonControl.Content = request.CloseButtonText;

        var showSelectableText = !string.IsNullOrWhiteSpace(request.SelectableText);
        SelectableTextLabelBlock.Visibility = showSelectableText && !string.IsNullOrWhiteSpace(request.SelectableTextLabel)
            ? Visibility.Visible
            : Visibility.Collapsed;
        SelectableTextBox.Visibility = showSelectableText
            ? Visibility.Visible
            : Visibility.Collapsed;
        SecondaryButtonControl.Visibility = string.IsNullOrWhiteSpace(request.SecondaryButtonText)
            ? Visibility.Collapsed
            : Visibility.Visible;
        CloseButtonControl.Visibility = string.IsNullOrWhiteSpace(request.CloseButtonText)
            ? Visibility.Collapsed
            : Visibility.Visible;
    }

    private void ApplySeverity(AppDialogSeverity severity)
    {
        switch (severity)
        {
            case AppDialogSeverity.Warning:
                DialogSeverityIcon.Symbol = SymbolRegular.Warning24;
                if (TryFindResource("SystemFillColorCautionBrush") is Brush cautionBrush)
                {
                    DialogSeverityIcon.Foreground = cautionBrush;
                }
                break;

            case AppDialogSeverity.Error:
                DialogSeverityIcon.Symbol = SymbolRegular.ErrorCircle24;
                if (TryFindResource("SystemFillColorCriticalBrush") is Brush criticalBrush)
                {
                    DialogSeverityIcon.Foreground = criticalBrush;
                }
                break;

            default:
                DialogSeverityIcon.Symbol = SymbolRegular.Info24;
                if (TryFindResource("SystemFillColorAttentionBrush") is Brush attentionBrush)
                {
                    DialogSeverityIcon.Foreground = attentionBrush;
                }
                break;
        }
    }

    private void MarkdownRichTextBox_OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        e.Handled = true;
        var forwardedEvent = new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta)
        {
            RoutedEvent = UIElement.MouseWheelEvent,
            Source = sender
        };
        DialogScrollViewer.RaiseEvent(forwardedEvent);
    }

    private void CopyTechnicalDetailsButton_OnClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_technicalDetails))
        {
            return;
        }

        try
        {
            Clipboard.SetText(_technicalDetails);
            CopyTechnicalDetailsButton.Content = _copiedButtonText;
        }
        catch (COMException)
        {
        }
        catch (ExternalException)
        {
        }
    }

    private void PrimaryButtonControl_OnClick(object sender, RoutedEventArgs e)
    {
        Result = AppDialogResult.Primary;
        DialogResult = true;
        Close();
    }

    private void SecondaryButtonControl_OnClick(object sender, RoutedEventArgs e)
    {
        Result = AppDialogResult.Secondary;
        DialogResult = false;
        Close();
    }

    private void CloseButtonControl_OnClick(object sender, RoutedEventArgs e)
    {
        Result = AppDialogResult.Close;
        DialogResult = false;
        Close();
    }
}
