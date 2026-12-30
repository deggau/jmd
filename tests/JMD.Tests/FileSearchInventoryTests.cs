using JMD.Core;
using Xunit;

namespace JMD.Tests;

public sealed class FileSearchInventoryTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("jmd-inventory-").FullName;
    public void Dispose() => Directory.Delete(_directory, recursive: true);

    private string Write(string name, string content = "needle")
    {
        var path = Path.Combine(_directory, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void Discover_CountsExtensionsCaseInsensitivelyAndIncludesExtensionlessFiles()
    {
        Write("one.txt");
        Write("two.TXT");
        Write("nested/source.cs");
        Write("README");
        Write("broken.dbf", "invalid DBF content");
        var result = FileSearchInventory.Discover([_directory], "*.*");
        Assert.Equal(5, result.Files.Count);
        Assert.Equal(4, result.Extensions.Count);
        Assert.Equal(2, result.Extensions.Single(group => group.Extension == ".txt").FileCount);
        Assert.Equal("Sem extensão", result.Extensions.Single(group => group.Extension == "").Label);
        Assert.Empty(result.Errors); // No content read during inventory.
    }

    [Fact]
    public void Discover_DeduplicatesOverlappingPathsAndHonorsPatternsAndRecursion()
    {
        var file = Write("one.txt");
        Write("two.md");
        Write("nested/three.txt");
        var recursive = FileSearchInventory.Discover([_directory, file, Path.Combine(_directory, "nested")], "*.txt;*.*");
        Assert.Equal(3, recursive.Files.Count);
        Assert.Equal(3, recursive.Extensions.Sum(group => group.FileCount));
        var topOnly = FileSearchInventory.Discover([_directory], "*.txt", includeSubdirectories: false);
        Assert.Equal(file, Assert.Single(topOnly.Files));
    }

    [Fact]
    public void Discover_ReportsMissingPathsWithoutLosingOtherFiles()
    {
        Write("one.txt");
        var result = FileSearchInventory.Discover([Path.Combine(_directory, "missing"), _directory], "*.*");
        Assert.Single(result.Errors);
        Assert.Single(result.Files);
    }

    [Fact]
    public void Discover_CanBeCanceled()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => FileSearchInventory.Discover([_directory], "*.*", cancellationToken: cancellation.Token));
    }

    [Fact]
    public void Search_OnlyOpensSelectedExtensionsAndSkipsExcludedBrokenDbf()
    {
        var selected = Write("one.TXT");
        Write("two.cs");
        Write("broken.dbf", "invalid DBF content");
        var result = FileTextSearch.Search([_directory], "*.*", "needle", true, true, selectedExtensions: [".TXT"]);
        Assert.Equal(1, result.FilesScanned);
        Assert.Equal(selected, Assert.Single(result.Matches).FilePath);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Search_CanSelectOnlyFilesWithoutExtension()
    {
        var selected = Write("README");
        Write("other.txt");
        var result = FileTextSearch.Search([_directory], "*.*", "needle", true, true, selectedExtensions: [""]);
        Assert.Equal(1, result.FilesScanned);
        Assert.Equal(selected, Assert.Single(result.Matches).FilePath);
    }

    [Fact]
    public void Search_EmptySelectionDoesNotFallBackToAllExtensions()
    {
        Write("one.txt");
        var result = FileTextSearch.Search([_directory], "*.*", "needle", true, true, selectedExtensions: []);
        Assert.Empty(result.Matches);
        Assert.Equal(0, result.FilesScanned);
        Assert.Empty(result.Errors);
    }

    [Fact]
    public void Search_ExtensionSelectionDoesNotBroadenFilenamePattern()
    {
        var selected = Write("wanted.txt");
        Write("other.txt");
        var result = FileTextSearch.Search([_directory], "wanted*", "needle", true, true, selectedExtensions: [".txt"]);
        Assert.Equal(1, result.FilesScanned);
        Assert.Equal(selected, Assert.Single(result.Matches).FilePath);
    }
}
