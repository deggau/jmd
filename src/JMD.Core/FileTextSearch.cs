using System.Collections.Concurrent;
using System.Diagnostics;

namespace JMD.Core;

public sealed record FileTextSearchMatch(string FilePath, int? LineNumber, string? LineText, string? ColumnName = null, bool IsDeleted = false);

public sealed record FileTextSearchResult(
    IReadOnlyList<FileTextSearchMatch> Matches,
    int FilesScanned,
    IReadOnlyList<string> Errors,
    bool Truncated);

public sealed record FileTextSearchProgress(int FilesDiscovered, int FilesScanned, string? CurrentFile);

public static class FileTextSearch
{
    public const int MaximumMatches = 5000;
    public const int MaximumPreviewLength = 400;

    public static FileTextSearchResult Search(IEnumerable<string> paths, string filePattern, string text,
        bool ignoreCase, bool showLine, bool includeSubdirectories = true,
        CancellationToken cancellationToken = default, IProgress<FileTextSearchProgress>? progress = null,
        int? maximumConcurrency = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("O texto pesquisado não pode ficar vazio.", nameof(text));
        var patterns = (string.IsNullOrWhiteSpace(filePattern) ? "*.*" : filePattern)
            .Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (patterns.Length == 0) patterns = ["*.*"];
        var comparison = ignoreCase ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var matches = new List<FileTextSearchMatch>();
        var errors = new ConcurrentQueue<string>();
        var concurrency = maximumConcurrency ?? Math.Clamp(Environment.ProcessorCount, 2, 8);
        if (concurrency < 1) throw new ArgumentOutOfRangeException(nameof(maximumConcurrency));
        var progressGate = new object();
        long lastReport = 0;
        void Report(int discovered, int scanned, string? currentFile, bool force = false)
        {
            if (progress is null) return;
            lock (progressGate)
            {
                var now = Stopwatch.GetTimestamp();
                if (!force && Stopwatch.GetElapsedTime(lastReport, now).TotalMilliseconds < 100) return;
                lastReport = now;
                progress.Report(new FileTextSearchProgress(discovered, scanned, currentFile));
            }
        }
        var files = new HashSet<string>(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

        bool MatchesPattern(string path) => patterns.Any(pattern =>
            System.IO.Enumeration.FileSystemName.MatchesSimpleExpression(pattern == "*.*" ? "*" : pattern,
                Path.GetFileName(path), ignoreCase: OperatingSystem.IsWindows()));

        foreach (var rawPath in paths.Where(path => !string.IsNullOrWhiteSpace(path)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var path = rawPath.Trim().Trim('"');
            try
            {
                if (File.Exists(path))
                {
                    if (MatchesPattern(path))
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
                    foreach (var candidate in Directory.EnumerateFiles(path, "*", options))
                    {
                        cancellationToken.ThrowIfCancellationRequested();
                        if (!MatchesPattern(candidate)) continue;
                        files.Add(Path.GetFullPath(candidate));
                        Report(files.Count, 0, null);
                    }
                }
                else
                {
                    errors.Enqueue($"Caminho não encontrado: {path}");
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                errors.Enqueue($"Não foi possível acessar {path}: {exception.Message}");
            }
        }

        var filesScanned = 0;
        var truncated = false;
        var matchesGate = new object();
        bool AddMatch(FileTextSearchMatch match)
        {
            lock (matchesGate)
            {
                if (matches.Count >= MaximumMatches)
                {
                    Volatile.Write(ref truncated, true);
                    return false;
                }
                matches.Add(match);
                return true;
            }
        }
        Report(files.Count, 0, null, force: true);
        Parallel.ForEach(files, new ParallelOptions { MaxDegreeOfParallelism = concurrency, CancellationToken = cancellationToken }, (file, loop) =>
        {
            if (Volatile.Read(ref truncated)) { loop.Stop(); return; }
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (FoxProDbfSearch.IsDbfFile(file))
                {
                    foreach (var match in FoxProDbfSearch.Search(file, text, comparison, cancellationToken))
                    {
                        if (Volatile.Read(ref truncated) || !AddMatch(match)) { loop.Stop(); return; }
                    }
                    return;
                }

                var foundInFile = false;
                var lineNumber = 0;
                foreach (var line in File.ReadLines(file))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (Volatile.Read(ref truncated)) { loop.Stop(); return; }
                    lineNumber++;
                    var matchIndex = line.IndexOf(text, comparison);
                    if (matchIndex < 0) continue;
                    foundInFile = true;
                    if (showLine)
                    {
                        if (!AddMatch(new FileTextSearchMatch(file, lineNumber, CreatePreview(line, matchIndex, text.Length)))) { loop.Stop(); return; }
                    }
                    if (!showLine) break;
                }
                if (foundInFile && !showLine)
                {
                    if (!AddMatch(new FileTextSearchMatch(file, null, null))) loop.Stop();
                }
            }
            catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                errors.Enqueue($"Não foi possível ler {file}: {exception.Message}");
            }
            finally
            {
                lock (progressGate)
                {
                    filesScanned++;
                    Report(files.Count, filesScanned, file);
                }
            }
        });

        Report(files.Count, filesScanned, null, force: true);
        return new FileTextSearchResult(matches.OrderBy(match => match.FilePath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(match => match.LineNumber).ToArray(), filesScanned, errors.Order(StringComparer.OrdinalIgnoreCase).ToArray(), truncated);
    }

    internal static string CreatePreview(string line, int matchIndex, int matchLength)
    {
        if (line.Length <= MaximumPreviewLength) return line;

        var start = Math.Max(0, matchIndex - Math.Max(0, (MaximumPreviewLength - matchLength) / 2));
        if (start + MaximumPreviewLength > line.Length)
            start = line.Length - MaximumPreviewLength;

        var preview = line.Substring(start, MaximumPreviewLength);
        return (start > 0 ? "…" : string.Empty)
            + preview
            + (start + MaximumPreviewLength < line.Length ? "…" : string.Empty);
    }
}
