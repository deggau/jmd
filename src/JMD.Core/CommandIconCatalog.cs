namespace JMD.Core;

public sealed record CommandIconDefinition(string Path, string Color);

/// <summary>Original 24-unit vector drawings shared by command surfaces.</summary>
public static class CommandIconCatalog
{
    private const string Green = "#B4F36A", Blue = "#81B7FF", Orange = "#FFC280", Violet = "#C3A1FF";
    public static IReadOnlyDictionary<string, CommandIconDefinition> All { get; } = new Dictionary<string, CommandIconDefinition>(StringComparer.Ordinal)
    {
        ["palette"] = new("M4,4 L9,4 9,9 4,9 Z M15,4 L20,4 20,9 15,9 Z M4,15 L9,15 9,20 4,20 Z M15,15 L20,15 20,20 15,20 Z", Green),
        ["applicationToolbox"] = new("M3,7 L21,7 21,20 3,20 Z M8,7 L8,4 16,4 16,7 M3,12 L21,12 M10,10 L14,10 14,14 10,14 Z", Green),
        ["clipboard"] = new("M8,5 L5,5 5,21 19,21 19,5 16,5 M8,3 L16,3 16,7 8,7 Z M8,12 L10,10 M14,12 L16,10 M8,16 L16,16", Blue),
        ["selection"] = new("M3,8 L3,3 8,3 M16,3 L21,3 21,8 M21,16 L21,21 16,21 M8,21 L3,21 3,16 M7,12 L17,12 M14,9 L17,12 14,15", Blue),
        ["upperCase"] = new("M3,20 L8,6 13,20 M5,15 L11,15 M16,10 L19,6 22,10 M19,6 L19,20", Green),
        ["lowerCase"] = new("M3,11 C12,5 13,20 5,20 C-1,20 1,12 12,14 M12,11 L12,20 M17,16 L20,20 23,16 M20,6 L20,20", Green),
        ["titleCase"] = new("M2,6 L14,6 M8,6 L8,20 M16,10 L22,10 M19,10 L19,20", Green),
        ["jsonPretty"] = new("M8,3 C4,3 7,10 3,12 C7,14 4,21 8,21 M16,3 C20,3 17,10 21,12 C17,14 20,21 16,21 M10,8 L14,8 M10,12 L14,12 M10,16 L14,16", Violet),
        ["jsonCompact"] = new("M7,4 L3,4 3,20 7,20 M17,4 L21,4 21,20 17,20 M7,12 L17,12 M10,9 L7,12 10,15 M14,9 L17,12 14,15", Violet),
        ["snippets"] = new("M6,3 L15,3 20,8 20,21 6,21 Z M15,3 L15,8 20,8 M9,12 L17,12 M9,16 L15,16", Blue),
        ["saveSnippet"] = new("M5,3 L16,3 20,7 20,21 5,21 Z M9,3 L9,9 16,9 16,3 M9,21 L9,15 16,15 16,21", Blue),
        ["draftSave"] = new("M4,16 L4,21 20,21 20,16 M12,3 L12,16 M7,11 L12,16 17,11", Orange),
        ["draftRestore"] = new("M4,16 L4,21 20,21 20,16 M12,16 L12,3 M7,8 L12,3 17,8", Orange),
        ["repeatNotification"] = new("M5,7 C7,2 18,2 20,8 M16,8 L20,8 20,4 M19,17 C17,22 6,22 4,16 M4,20 L4,16 8,16", Orange),
        ["searchFiles"] = new("M3,8 L3,4 10,4 13,7 21,7 21,12 M3,8 L3,20 10,20 M17,11 A4,4 0 1 0 17,19 A4,4 0 1 0 17,11 M20,18 L23,21", Blue),
        ["copyExplorerPaths"] = new("M3,6 L9,6 12,9 21,9 21,20 3,20 Z M7,13 L11,13 M14,13 L17,13 M10,16 L14,16", Blue),
        ["applicationUsageReport"] = new("M3,3 L3,21 22,21 M7,17 L7,12 M12,17 L12,7 M17,17 L17,4", Violet),
        ["todoCreate"] = new("M4,4 L20,4 20,21 4,21 Z M8,2 L16,2 16,6 8,6 M8,13 L16,13 M12,9 L12,17", Green),
        ["todoAppendSelection"] = new("M4,4 L17,4 17,10 M4,4 L4,21 17,21 17,18 M8,9 L12,9 M8,13 L12,13 M16,14 L23,14 M20,10 L20,18", Green),
        ["todoPanel"] = new("M3,3 L21,3 21,21 3,21 Z M9,3 L9,21 M12,8 L18,8 M12,12 L18,12 M12,16 L16,16", Green),
        ["todoPanelClose"] = new("M3,3 L21,3 21,21 3,21 Z M9,3 L9,21 M12,9 L18,15 M18,9 L12,15", Green),
        ["screenShare"] = new("M7,2 L17,2 17,22 7,22 Z M10,5 L14,5 M11,19 L13,19 M3,12 L7,12 M3,9 L3,15 M17,12 L21,12 M21,9 L21,15", Blue),
        ["desktopScreenShare"] = new("M2,4 L22,4 22,17 2,17 Z M12,17 L12,21 M7,21 L17,21 M9,10 L15,10 M12,7 L15,10 12,13", Blue),
        ["about"] = new("M12,2 A10,10 0 1 0 12,22 A10,10 0 1 0 12,2 M12,6 L12,7 M12,10 L12,18", Blue),
        ["checkUpdates"] = new("M4,9 C6,2 18,2 21,9 M17,9 L21,9 21,5 M3,15 C6,22 18,22 20,15 M3,19 L3,15 7,15 M12,8 L12,16 M9,13 L12,16 15,13", Blue),
        ["transcribe"] = new("M9,3 L15,3 15,13 C15,17 9,17 9,13 Z M5,11 L5,13 C5,22 19,22 19,13 L19,11 M12,20 L12,23", Violet),
        ["disableJmdForApp"] = new("M3,4 L21,4 21,20 3,20 Z M3,8 L21,8 M7,11 L17,17 M17,11 L7,17", Orange),
        ["enableJmdForApp"] = new("M3,4 L21,4 21,20 3,20 Z M3,8 L21,8 M7,14 L11,17 18,11", Green),
        ["hibernate"] = new("M18,3 C8,-1 1,9 6,17 C11,25 23,19 21,13 C11,18 6,6 18,3 Z", Violet),
        ["suspend"] = new("M5,5 L19,5 5,19 19,19 M12,9 L17,9 12,14 17,14", Violet),
        ["lock"] = new("M5,10 L19,10 19,22 5,22 Z M8,10 L8,6 C8,0 16,0 16,6 L16,10 M12,14 L12,18", Orange),
        ["createCustomShortcut"] = new("M4,5 L10,5 10,11 4,11 Z M15,14 L21,14 21,20 15,20 Z M10,8 L18,8 18,14 M3,18 L9,18 M6,15 L6,21", Green),
        ["workflowStudio"] = new("M3,3 L10,3 10,10 3,10 Z M14,14 L21,14 21,21 14,21 Z M10,6 L18,6 18,14 M6,10 L6,18 14,18", Green),
        ["settings"] = new("M4,6 L20,6 M4,12 L20,12 M4,18 L20,18 M8,3 L8,9 M16,9 L16,15 M10,15 L10,21", Blue),
        ["workflow"] = new("M3,3 L10,3 10,10 3,10 Z M14,14 L21,14 21,21 14,21 Z M10,6 L18,6 18,14 M6,10 L6,18 14,18", Green)
    };

    public static CommandIconDefinition ForCommand(string id) => All.GetValueOrDefault(id, All["workflow"]);
}
