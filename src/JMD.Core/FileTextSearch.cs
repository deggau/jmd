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
        int? maximumConcurrency = null, IReadOnlyCollection<string>? selectedExtensions = null)
    {
        ArgumentNullException.ThrowIfNull(paths);
        if (string.IsNullOrWhiteSpace(text)) throw new ArgumentException("O texto pesquisado não pode ficar vazio.", nameof(text));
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
        var inventory = FileSearchInventory.Discover(paths, filePattern, includeSubdirectories, cancellationToken, progress);
        foreach (var error in inventory.Errors) errors.Enqueue(error);
        var extensions = selectedExtensions is null ? null : new HashSet<string>(selectedExtensions, StringComparer.OrdinalIgnoreCase);
        var files = inventory.Files.Where(file => extensions is null || extensions.Contains(FileSearchInventory.GetExtension(file))).ToArray();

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
        Report(files.Length, 0, null, force: true);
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
                    Report(files.Length, filesScanned, file);
                }
            }
        });

        Report(files.Length, filesScanned, null, force: true);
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
