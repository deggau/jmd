using System.Diagnostics;
using System.IO.Enumeration;

namespace JMD.Core;

public sealed record FileSearchExtensionGroup(string Extension, int FileCount)
{
    public string Label => Extension.Length == 0 ? "Sem extensão" : Extension;
}

public sealed record FileSearchInventoryResult(
    IReadOnlyList<string> Files,
    IReadOnlyList<FileSearchExtensionGroup> Extensions,
    IReadOnlyList<string> Errors);

public static class FileSearchInventory
{
    public static string GetExtension(string path) => Path.GetExtension(path).ToLowerInvariant();

    // Only enumerate names; counting never opens file contents (including DBFs).
    public static FileSearchInventoryResult Discover(IEnumerable<string> paths, string filePattern,
        bool includeSubdirectories = true, CancellationToken cancellationToken = default,
        IProgress<FileTextSearchProgress>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        cancellationToken.ThrowIfCancellationRequested();
        var patterns = (string.IsNullOrWhiteSpace(filePattern) ? "*.*" : filePattern)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (patterns.Length == 0) patterns = ["*.*"];
        var files = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        var errors = new List<string>();
        long lastReport = 0;
        void AddFile(string path)
        {
            if (!patterns.Any(pattern => FileSystemName.MatchesSimpleExpression(pattern == "*.*" ? "*" : pattern,
                Path.GetFileName(path), ignoreCase: OperatingSystem.IsWindows()))) return;
            if (!files.Add(Path.GetFullPath(path))) return;
            var now = Stopwatch.GetTimestamp();
            if (progress is null || Stopwatch.GetElapsedTime(lastReport, now).TotalMilliseconds < 100) return;
            lastReport = now;
            progress.Report(new(files.Count, 0, null));
        }

        foreach (var rawPath in paths.Where(path => !string.IsNullOrWhiteSpace(path)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = rawPath.Trim().Trim('"');
            try
            {
                if (File.Exists(path)) AddFile(path);
                else if (Directory.Exists(path))
                {
                    var options = new EnumerationOptions
                    {
                        RecurseSubdirectories = includeSubdirectories,
                        IgnoreInaccessible = true,
                        ReturnSpecialDirectories = false,
                        AttributesToSkip = FileAttributes.ReparsePoint
                    };
                    foreach (var file in Directory.EnumerateFiles(path, "*", options))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        AddFile(file);
                    }
                }
                else errors.Add($"Caminho não encontrado: {path}");
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { errors.Add($"Não foi possível acessar {path}: {exception.Message}"); }
        }
        cancellationToken.ThrowIfCancellationRequested();
        progress?.Report(new(files.Count, 0, null));
        var extensions = files.GroupBy(GetExtension, StringComparer.OrdinalIgnoreCase)
            .Select(group => new FileSearchExtensionGroup(group.Key, group.Count()))
            .OrderByDescending(group => group.FileCount).ThenBy(group => group.Extension, StringComparer.OrdinalIgnoreCase).ToArray();
        return new(files.ToArray(), extensions, errors);
    }
}
