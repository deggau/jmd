using JMD.Core;
using Xunit;

namespace JMD.Tests;

public sealed class FileTextSearchTests
{
    [Fact]
    public void Search_ReturnsMatchingLinesAndHonorsCaseOption()
    {
        var directory = CreateDirectory();
        try
        {
            File.WriteAllText(Path.Combine(directory, "one.txt"), "First Needle\nsecond needle\n");
            File.WriteAllText(Path.Combine(directory, "two.md"), "needle elsewhere\n");

            var matches = FileTextSearch.Search([directory], "*.txt", "Needle", ignoreCase: true, showLine: true);

            Assert.Equal(1, matches.FilesScanned);
            Assert.Equal(2, matches.Matches.Count);
            Assert.Equal([1, 2], matches.Matches.Select(match => match.LineNumber));

            var caseSensitive = FileTextSearch.Search([directory], "*.txt", "Needle", ignoreCase: false, showLine: true);
            Assert.Single(caseSensitive.Matches);
            Assert.Equal(1, caseSensitive.Matches[0].LineNumber);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Search_CanReturnOnlyOneMatchPerFile_AndAcceptMultiplePatterns()
    {
        var directory = CreateDirectory();
        try
        {
            File.WriteAllText(Path.Combine(directory, "one.txt"), "needle\nneedle again\n");
            File.WriteAllText(Path.Combine(directory, "two.md"), "needle\n");
            File.WriteAllText(Path.Combine(directory, "three.cs"), "needle\n");

            var result = FileTextSearch.Search([directory], "*.txt;*.md", "needle", ignoreCase: true, showLine: false);

            Assert.Equal(2, result.FilesScanned);
            Assert.Equal(2, result.Matches.Count);
            Assert.All(result.Matches, match => Assert.Null(match.LineNumber));
            Assert.All(result.Matches, match => Assert.Null(match.LineText));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Search_AcceptsAFilePathAndReportsMissingPaths()
    {
        var directory = CreateDirectory();
        try
        {
            var file = Path.Combine(directory, "source.txt");
            File.WriteAllText(file, "find me");
            var result = FileTextSearch.Search([file, Path.Combine(directory, "missing")], "*.txt", "find", ignoreCase: true, showLine: true);

            Assert.Single(result.Matches);
            Assert.Single(result.Errors);
            Assert.Equal(file, result.Matches[0].FilePath);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static string CreateDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"jmd-file-search-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
