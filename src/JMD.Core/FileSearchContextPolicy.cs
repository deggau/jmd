namespace JMD.Core;

public sealed record FileSearchContext(IReadOnlyList<string> Paths, string? Query);

public static class FileSearchContextPolicy
{
    // Recognition is syntactic: an unavailable network share must not block the UI.
    public static IReadOnlyList<string> ParsePaths(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        var paths = new List<string>();
        foreach (var line in text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var path = Environment.ExpandEnvironmentVariables(line.Trim().Trim('"'));
            if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && uri.IsFile) path = uri.LocalPath;
            var drivePath = path.Length >= 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/';
            var networkPath = path.StartsWith(@"\\", StringComparison.Ordinal) &&
                path.TrimStart('\\').Split('\\', StringSplitOptions.RemoveEmptyEntries).Length >= 2;
            var unixPath = !OperatingSystem.IsWindows() && path.StartsWith('/');
            if ((!drivePath && !networkPath && !unixPath) || path.Contains('\0')) return [];
            paths.Add(path);
        }
        return paths.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static FileSearchContext Resolve(string? selectedText, IReadOnlyList<string> explorerSelection,
        string? explorerDirectory, IReadOnlyList<string> clipboardPaths)
    {
        var selectedPaths = ParsePaths(selectedText);
        if (selectedPaths.Count > 0) return new(selectedPaths, null);
        var paths = explorerSelection.Count > 0 ? explorerSelection
            : !string.IsNullOrWhiteSpace(explorerDirectory) ? [explorerDirectory]
            : clipboardPaths;
        return new(paths, selectedText);
    }
}
