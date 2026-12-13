using System;
using System.Collections.Generic;

namespace BetterBTD.Services.Shell.Localization;

public sealed partial class LocalizationService
{
    private static Dictionary<string, string> BuildZhCnResources() => MergeResources(
        BuildZhCnShellResources(),
        BuildZhCnErrorResources(),
        BuildZhCnStartResources(),
        BuildZhCnCaptureTestResources(),
        BuildZhCnTasksResources(),
        BuildZhCnToolsResources(),
        BuildZhCnTextEditorResources(),
        BuildZhCnLibraryResources(),
        BuildZhCnEditorResources(),
        BuildZhCnScriptRuntimeResources(),
        BuildZhCnEditorPlacementResources(),
        BuildZhCnGameElementsResources());

    private static Dictionary<string, string> BuildEnUsResources() => MergeResources(
        BuildEnUsShellResources(),
        BuildEnUsErrorResources(),
        BuildEnUsStartResources(),
        BuildEnUsCaptureTestResources(),
        BuildEnUsTasksResources(),
        BuildEnUsToolsResources(),
        BuildEnUsTextEditorResources(),
        BuildEnUsLibraryResources(),
        BuildEnUsEditorResources(),
        BuildEnUsScriptRuntimeResources(),
        BuildEnUsEditorPlacementResources(),
        BuildEnUsGameElementsResources());

    private static Dictionary<string, string> MergeResources(params Dictionary<string, string>[] groups)
    {
        var merged = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var group in groups)
        {
            foreach (var pair in group)
            {
                merged[pair.Key] = pair.Value;
            }
        }

        return merged;
    }
}
