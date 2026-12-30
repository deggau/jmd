using JMD.Core;
using Xunit;

namespace JMD.Tests;

public sealed class FileSearchContextPolicyTests
{
    [Theory]
    [InlineData(@"C:\projetos\arquivo.dbf")]
    [InlineData(@"D:\pasta com espaços\")]
    [InlineData(@"\\servidor\compartilhamento\pasta\arquivo.txt")]
    [InlineData(@"\\?\UNC\servidor\compartilhamento\arquivo.txt")]
    [InlineData("file:///C:/pasta/arquivo.txt")]
    [InlineData("file://servidor/compartilhamento/arquivo.txt")]
    public void RecognizesPathsWithoutAccessingTheFileSystem(string path) => Assert.Single(FileSearchContextPolicy.ParsePaths(path));

    [Theory]
    [InlineData("texto comum")]
    [InlineData("https://example.com/file.txt")]
    [InlineData("needle\nC:\\pasta")]
    [InlineData("C:relative.txt")]
    public void KeepsOrdinaryTextAsQuery(string text)
    {
        var context = FileSearchContextPolicy.Resolve(text, [], null, []);
        Assert.Empty(context.Paths);
        Assert.Equal(text, context.Query);
    }

    [Fact]
    public void SelectedPathsOverrideStaleClipboardAndDoNotBecomeQuery()
    {
        var context = FileSearchContextPolicy.Resolve("\"C:\\first.txt\"\r\n\"\\\\server\\share\\second.txt\"", [], null, [@"C:\stale"]);
        Assert.Equal(2, context.Paths.Count);
        Assert.Null(context.Query);
    }

    [Fact]
    public void ExplorerSelectionAndDirectoryTakePrecedenceOverClipboard()
    {
        var selection = FileSearchContextPolicy.Resolve("needle", [@"C:\one", @"C:\two"], @"C:\folder", [@"C:\stale"]);
        Assert.Equal([@"C:\one", @"C:\two"], selection.Paths);
        Assert.Equal("needle", selection.Query);
        var folder = FileSearchContextPolicy.Resolve(null, [], @"C:\folder", [@"C:\stale"]);
        Assert.Equal([@"C:\folder"], folder.Paths);
        var fallback = FileSearchContextPolicy.Resolve(null, [], null, [@"C:\copied"]);
        Assert.Equal([@"C:\copied"], fallback.Paths);
    }
}
