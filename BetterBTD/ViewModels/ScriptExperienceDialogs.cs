namespace BetterBTD.ViewModels;

internal static class ScriptExperienceDialogs
{
    internal static bool? Ask(LocalizationService text, AppDialogService dialogs, string prompt, string primary, string secondary)
    {
        var result = dialogs.Show(new AppDialogRequest
        {
            Title = text.T("Library.Experience.Title"),
            Message = text.T("Library.Experience." + prompt),
            PrimaryButtonText = text.T("Library.Experience." + primary),
            SecondaryButtonText = text.T("Library.Experience." + secondary),
            CloseButtonText = text.T("Library.Dialog.Cancel")
        });
        return result switch
        {
            AppDialogResult.Primary => true,
            AppDialogResult.Secondary => false,
            _ => null
        };
    }

    internal static bool? AskOverwrite(LocalizationService text, AppDialogService dialogs, bool scripts = false) =>
        Ask(text, dialogs, scripts ? "ImportScripts" : "Import", "Keep", "Overwrite") is bool keep ? !keep : null;

    internal static void Report(LocalizationService text, AppDialogService dialogs, ExperienceImportResult result) =>
        dialogs.Show(new AppDialogRequest
        {
            Title = text.T("Library.Experience.Title"),
            Message = string.Format(text.T("Library.Experience.Summary"), result.Imported, result.Kept,
                result.Missing, result.Mismatched, result.Expired, result.Invalid),
            PrimaryButtonText = text.T("Library.Dialog.Primary")
        });
}
