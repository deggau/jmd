namespace JMD.Core;

public sealed record FileTextSearchMatch(string FilePath, int? LineNumber, string? LineText);

public sealed record FileTextSearchResult(
    IReadOnlyList<FileTextSearchMatch> Matches,
    int FilesScanned,
    IReadOnlyList<string> Errors,
    bool Truncated);

public sealed record FileTextSearchProgress(int FilesDiscovered, int FilesScanned, string? CurrentFile);

public static class FileTextSearch
{
    public const int MaximumMatches = 5000;

    public static FileTextSearchResult Search(IEnumerable<string> paths, string filePattern, string text,
        bool ignoreCase, bool showLine, bool includeSubdirectories = true,
        CancellationToken cancellationToken = default, IProgress<FileTextSearchProgress>? progress = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("O texto pesquisado não pode ficar vazio.", nameof(text));
        var patterns = (string.IsNullOrWhiteSpace(filePattern) ? "*.*" : filePattern)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (patterns.Length == 0) patterns = ["*.*"];
        var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var matches = new List<FileTextSearchMatch>();
        var errors = new List<string>();
        var files = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        foreach (var rawPath in paths.Where(path => !string.IsNullOrWhiteSpace(path)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = rawPath.Trim().Trim('"');
            try
            {
                if (File.Exists(path))
                {
                    if (patterns.Any(candidate => System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(candidate, Path.GetFileName(path), ignoreCase: OperatingSystem.IsWindows())))
                        files.Add(Path.GetFullPath(path));
                }
                else if (Directory.Exists(path))
                {
                    var options = new EnumerationOptions
                    {
                        RecurseSubdirectories = includeSubdirectories,
                        IgnoreInaccessible = true,
                        ReturnSpecialDirectories = false,
                        AttributesToSkip = FileAttributes.ReparsePoint
                    };
                    foreach (var candidatePattern in patterns)
                        foreach (var candidate in Directory.EnumerateFiles(path, candidatePattern, options))
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            files.Add(candidate);
                            progress?.Report(new FileTextSearchProgress(files.Count, 0, null));
                        }
                }
                else
                {
                    errors.Add($"Caminho não encontrado: {path}");
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                errors.Add($"Não foi possível acessar {path}: {exception.Message}");
            }
        }

        var filesScanned = 0;
        var truncated = false;
        foreach (var file in files.OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            filesScanned++;
            progress?.Report(new FileTextSearchProgress(files.Count, filesScanned, file));
            try
            {
                var foundInFile = false;
                var lineNumber = 0;
                foreach (var line in File.ReadLines(file))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    lineNumber++;
                    if (!line.Contains(text, comparison)) continue;
                    foundInFile = true;
                    if (showLine)
                    {
                        if (matches.Count >= MaximumMatches)
                        {
                            truncated = true;
                            return new FileTextSearchResult(matches, filesScanned, errors, truncated);
                        }
                        matches.Add(new FileTextSearchMatch(file, lineNumber, line));
                    }
                    if (!showLine) break;
                }
                if (foundInFile && !showLine)
                {
                    if (matches.Count >= MaximumMatches)
                    {
                        truncated = true;
                        return new FileTextSearchResult(matches, filesScanned, errors, truncated);
                    }
                    matches.Add(new FileTextSearchMatch(file, null, null));
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                errors.Add($"Não foi possível ler {file}: {exception.Message}");
            }
        }

        return new FileTextSearchResult(matches, filesScanned, errors, truncated);
    }
}
