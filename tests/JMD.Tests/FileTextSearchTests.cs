using JMD.Core;
using Xunit;

namespace JMD.Tests;

public sealed class FileTextSearchTests
{
    [Fact]
    public void Search_ParallelAndSequentialResultsAgreeWithoutDuplicates()
    {
        var directory = CreateDirectory();
        try
        {
            var subdirectory = Directory.CreateDirectory(Path.Combine(directory, "nested")).FullName;
            for (var index = 0; index < 40; index++)
                File.WriteAllText(Path.Combine(index % 2 == 0 ? directory : subdirectory, $"{index:D3}.txt"), "needle\nother\nneedle");
            var sequential = FileTextSearch.Search([directory], "*.txt", "needle", true, true, maximumConcurrency: 1);
            var parallel = FileTextSearch.Search([directory, subdirectory], "*.txt;*.*", "needle", true, true, maximumConcurrency: 4);
            Assert.Equal(40, parallel.FilesScanned);
            Assert.Equal(sequential.Matches, parallel.Matches);
            Assert.Empty(parallel.Errors);
            Assert.False(parallel.Truncated);
            var topOnly = FileTextSearch.Search([directory], "*.txt", "needle", true, false, includeSubdirectories: false);
            Assert.Equal(20, topOnly.FilesScanned);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [InlineData(5000, false)]
    [InlineData(5001, true)]
    public void Search_ParallelLimitIsExact(int count, bool truncated)
    {
        var directory = CreateDirectory();
        try
        {
            File.WriteAllLines(Path.Combine(directory, "one.txt"), Enumerable.Repeat("needle", count / 2));
            File.WriteAllLines(Path.Combine(directory, "two.txt"), Enumerable.Repeat("needle", count - count / 2));
            var result = FileTextSearch.Search([directory], "*.*", "needle", true, true, maximumConcurrency: 4);
            Assert.Equal(FileTextSearch.MaximumMatches, result.Matches.Count);
            Assert.Equal(truncated, result.Truncated);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Search_HonorsCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => FileTextSearch.Search([Path.GetTempPath()], "*.*", "needle", true, true,
            cancellationToken: cancellation.Token));
    }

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

    [Fact]
    public void Search_LimitsLongLinePreviewAndKeepsTheMatchVisible()
    {
        var directory = CreateDirectory();
        try
        {
            var file = Path.Combine(directory, "single-line.txt");
            var content = new string('a', 1200) + "needle" + new string('b', 1200);
            File.WriteAllText(file, content);

            var result = FileTextSearch.Search([file], "*.txt", "needle", ignoreCase: true, showLine: true);

            var preview = Assert.Single(result.Matches).LineText!;
            Assert.True(preview.Length <= FileTextSearch.MaximumPreviewLength + 2);
            Assert.Contains("needle", preview);
            Assert.StartsWith("…", preview);
            Assert.EndsWith("…", preview);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Search_ReadsFoxProTablesAndMemoSource_IncludingDeletedRecords()
    {
        var directory = CreateDirectory();
        try
        {
            var tablePath = Path.Combine(directory, "form.scx");
            WriteFoxProFormTable(tablePath);

            var result = FileTextSearch.Search([tablePath], "*.scx", "Needle", ignoreCase: true, showLine: true);

            Assert.Equal(2, result.Matches.Count);
            Assert.All(result.Matches, match => Assert.Equal("Methods", match.ColumnName));
            Assert.Equal([1, 2], result.Matches.Select(match => match.LineNumber));
            Assert.Equal([false, true], result.Matches.Select(match => match.IsDeleted));
            Assert.All(result.Matches, match => Assert.Contains("Needle", match.LineText));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void Search_ContinuesAfterMalformedDbfAndDoesNotMisclassifyOrdinaryFiles()
    {
        var directory = CreateDirectory();
        try
        {
            var falseDbf = new byte[64];
            falseDbf[0] = 0x03;
            File.WriteAllBytes(Path.Combine(directory, "ordinary.bin"), falseDbf);
            var malformedDbf = new byte[64];
            malformedDbf[0] = 0x03;
            File.WriteAllBytes(Path.Combine(directory, "broken.dbf"), malformedDbf);
            File.WriteAllText(Path.Combine(directory, "good.txt"), "needle in a readable file");

            var result = FileTextSearch.Search([directory], "*.*", "needle", ignoreCase: true, showLine: true);

            Assert.Equal(3, result.FilesScanned);
            Assert.Single(result.Matches);
            Assert.EndsWith("good.txt", result.Matches[0].FilePath, StringComparison.OrdinalIgnoreCase);
            Assert.Single(result.Errors);
            Assert.Contains("broken.dbf", result.Errors[0], StringComparison.OrdinalIgnoreCase);
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static void WriteFoxProFormTable(string tablePath)
    {
        const ushort headerLength = 97;
        const ushort recordLength = 25;
        var header = new byte[headerLength];
        header[0] = 0x30;
        BitConverter.GetBytes(2u).CopyTo(header, 4);
        BitConverter.GetBytes(headerLength).CopyTo(header, 8);
        BitConverter.GetBytes(recordLength).CopyTo(header, 10);
        header[29] = 0x03;
        WriteFieldDescriptor(header, 32, "Name", 'C', 20);
        WriteFieldDescriptor(header, 64, "Methods", 'M', 4);
        header[96] = 0x0D;

        var activeMemo = new string('x', 16 * 1024 * 1024 + 1) + "\nNeedle in active source";
        var activeMemoBytes = System.Text.Encoding.ASCII.GetBytes(activeMemo);
        var deletedMemoBlock = (int)Math.Ceiling((512d + 8 + activeMemoBytes.Length) / 512d);
        var deletedMemo = "PROCEDURE Init\nNeedle in deleted source";
        var deletedMemoBytes = System.Text.Encoding.ASCII.GetBytes(deletedMemo);

        using (var stream = File.Create(tablePath))
        {
            stream.Write(header);
            WriteRecord(stream, ' ', "Active", 1);
            WriteRecord(stream, '*', "Deleted", deletedMemoBlock);
            stream.WriteByte(0x1A);
        }

        var memoPath = Path.ChangeExtension(tablePath, ".sct");
        var memo = new byte[deletedMemoBlock * 512 + 8 + deletedMemoBytes.Length];
        memo[6] = 0x02;
        memo[7] = 0x00;
        WriteMemo(memo, 512, activeMemo);
        WriteMemo(memo, deletedMemoBlock * 512, deletedMemo);
        File.WriteAllBytes(memoPath, memo);
    }

    private static void WriteFieldDescriptor(byte[] header, int offset, string name, char type, byte length)
    {
        System.Text.Encoding.ASCII.GetBytes(name).CopyTo(header, offset);
        header[offset + 11] = (byte)type;
        header[offset + 16] = length;
    }

    private static void WriteRecord(Stream stream, char deletedMarker, string name, int memoBlock)
    {
        stream.WriteByte((byte)deletedMarker);
        var nameBytes = new byte[20];
        System.Text.Encoding.ASCII.GetBytes(name).CopyTo(nameBytes, 0);
        stream.Write(nameBytes);
        stream.Write(BitConverter.GetBytes(memoBlock));
    }

    private static void WriteMemo(byte[] file, int offset, string text)
    {
        var bytes = System.Text.Encoding.ASCII.GetBytes(text);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(offset, 4), 1);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(offset + 4, 4), (uint)bytes.Length);
        bytes.CopyTo(file, offset + 8);
    }

    private static string CreateDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"jmd-file-search-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        return directory;
    }
}
