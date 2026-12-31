using JMD.Core;
using Xunit;

namespace JMD.Tests;

public sealed class CommandIconCatalogTests
{
    [Fact]
    public void EveryBuiltInCommandHasAnExplicitVectorIcon()
    {
        string[] commands = ["palette", "applicationToolbox", "clipboard", "selection", "upperCase", "lowerCase", "titleCase",
            "jsonPretty", "jsonCompact", "snippets", "saveSnippet", "draftSave", "draftRestore", "repeatNotification", "searchFiles",
            "copyExplorerPaths", "applicationUsageReport", "todoCreate", "todoAppendSelection", "todoPanel", "todoPanelClose",
            "screenShare", "desktopScreenShare", "about", "checkUpdates", "transcribe", "disableJmdForApp", "enableJmdForApp",
            "hibernate", "suspend", "lock", "createCustomShortcut", "workflowStudio"];
        foreach (var command in commands)
        {
            Assert.True(CommandIconCatalog.All.ContainsKey(command), command);
            var icon = CommandIconCatalog.ForCommand(command);
            Assert.StartsWith("M", icon.Path); Assert.Matches("^#[0-9A-F]{6}$", icon.Color);
        }
    }

    [Fact]
    public void NewWorkflowsHaveTheSameRecognizableDefaultWithoutAnExternalImage()
    {
        Assert.Equal(CommandIconCatalog.All["workflow"], CommandIconCatalog.ForCommand("custom:one"));
        Assert.Equal(CommandIconCatalog.ForCommand("custom:one"), CommandIconCatalog.ForCommand("custom:two"));
        Assert.NotEqual(CommandIconCatalog.ForCommand("selection"), CommandIconCatalog.ForCommand("clipboard"));
    }
}
