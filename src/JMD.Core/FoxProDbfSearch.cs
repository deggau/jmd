using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace JMD.Core;

internal static class FoxProDbfSearch
{
    private static readonly HashSet<string> FoxProTableExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".dbf", ".scx", ".vcx", ".frx", ".lbx", ".mnx", ".pjx", ".dbc"
    };

    public static bool IsDbfFile(string path)
    {
        if (FoxProTableExtensions.Contains(Path.GetExtension(path))) return true;

        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length < 32) return false;
            Span<byte> header = stackalloc byte[32];
            if (stream.Read(header) != header.Length) return false;
            var version = header[0];
            if (version is not (0x02 or 0x03 or 0x04 or 0x05 or 0x30 or 0x31 or 0x32 or 0x43 or 0x63 or 0x83 or 0x8B or 0x8E or 0xCB or 0xF5 or 0xFB))
                return false;
            var headerLength = BinaryPrimitives.ReadUInt16LittleEndian(header[8..10]);
            var recordLength = BinaryPrimitives.ReadUInt16LittleEndian(header[10..12]);
            if (headerLength < 33 || headerLength > stream.Length || recordLength < 1) return false;
            stream.Position = headerLength - 1;
            return stream.ReadByte() == 0x0D;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static IEnumerable<FileTextSearchMatch> Search(string path, string query, StringComparison comparison, CancellationToken cancellationToken)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var reader = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
        if (stream.Length < 32) throw new InvalidDataException("Cabeçalho DBF incompleto.");

        var header = reader.ReadBytes(32);
        var recordCount = BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(4, 4));
        var headerLength = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(8, 2));
        var recordLength = BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(10, 2));
        if (headerLength < 33 || headerLength > stream.Length || recordLength < 1)
            throw new InvalidDataException("Cabeçalho DBF inválido.");

        var encoding = GetEncoding(header[29]);
        var fields = ReadFields(reader, headerLength, recordLength, encoding);
        var memoPath = Path.ChangeExtension(path, GetMemoExtension(Path.GetExtension(path)));
        using var memoStream = File.Exists(memoPath) ? new FileStream(memoPath, FileMode.Open, FileAccess.Read, FileShare.Read) : null;
        var memoBlockSize = ReadMemoBlockSize(memoStream);

        stream.Position = headerLength;
        for (uint recordNumber = 1; recordNumber <= recordCount; recordNumber++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (stream.Position + recordLength > stream.Length) throw new InvalidDataException("O arquivo DBF terminou antes do último registro.");
            var record = reader.ReadBytes(recordLength);
            if (record.Length != recordLength) throw new InvalidDataException("Registro DBF incompleto.");
            var deleted = record[0] == (byte)'*';

            foreach (var field in fields)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var bytes = record.AsSpan(field.Offset, field.Length);
                var value = field.Type == 'M'
                    ? ReadMemo(memoStream, memoBlockSize, bytes, encoding)
                    : DecodeField(field.Type, bytes, encoding);
                if (string.IsNullOrEmpty(value)) continue;
                var matchIndex = value.IndexOf(query, comparison);
                if (matchIndex < 0) continue;

                yield return new FileTextSearchMatch(path, checked((int)recordNumber),
                    FileTextSearch.CreatePreview(value, matchIndex, query.Length), field.Name, deleted);
            }
        }
    }

    private static List<DbfField> ReadFields(BinaryReader reader, ushort headerLength, ushort recordLength, Encoding encoding)
    {
        var fields = new List<DbfField>();
        var stream = reader.BaseStream;
        stream.Position = 32;
        var offset = 1;
        while (stream.Position < headerLength)
        {
            var next = stream.ReadByte();
            if (next < 0) throw new InvalidDataException("Descritor de coluna DBF incompleto.");
            stream.Position--;
            if (next == 0x0D) break;
            var descriptor = reader.ReadBytes(32);
            if (descriptor.Length != 32) throw new InvalidDataException("Descritor de coluna DBF incompleto.");
            var nameEnd = Array.IndexOf(descriptor, (byte)0, 0, 11);
            if (nameEnd < 0) nameEnd = 11;
            var name = encoding.GetString(descriptor, 0, nameEnd).Trim();
            var type = (char)descriptor[11];
            var length = descriptor[16];
            if (length == 0) continue;
            if (offset + length > recordLength) throw new InvalidDataException("Colunas DBF excedem o tamanho do registro.");
            fields.Add(new DbfField(name, type, offset, length));
            offset += length;
        }

        if (fields.Count == 0) throw new InvalidDataException("O arquivo DBF não contém colunas reconhecíveis.");
        return fields;
    }

    private static Encoding GetEncoding(byte codePage)
    {
        if (codePage == 0xF0) return new UTF8Encoding(false, false);
        var codePageNumber = codePage switch
        {
            0x01 => 437,
            0x02 => 850,
            0x03 or 0x57 or 0x58 => 1252,
            0x64 => 852,
            0x65 => 866,
            0x66 => 865,
            0x67 => 861,
            0x6A => 737,
            0x7A => 936,
            0x7B => 932,
            0x7C => 874,
            0x7D => 1255,
            0x7E => 1256,
            0xC8 => 1250,
            0xC9 => 1251,
            0xCA => 1254,
            0xCB => 1253,
            0xCC => 1257,
            _ => 0
        };
        if (codePageNumber == 0) return Encoding.Latin1;

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(codePageNumber, EncoderFallback.ReplacementFallback, DecoderFallback.ReplacementFallback);
    }

    private static int ReadMemoBlockSize(FileStream? memoStream)
    {
        if (memoStream is null || memoStream.Length < 8) return 512;
        Span<byte> value = stackalloc byte[2];
        memoStream.Position = 6;
        if (memoStream.Read(value) != 2) return 512;
        var size = BinaryPrimitives.ReadUInt16BigEndian(value);
        return size == 0 ? 512 : size;
    }

    private static string GetMemoExtension(string tableExtension) => tableExtension.ToLowerInvariant() switch
    {
        ".scx" => ".sct",
        ".vcx" => ".vct",
        ".frx" => ".frt",
        ".lbx" => ".lbt",
        ".mnx" => ".mnt",
        ".pjx" => ".pjt",
        ".dbc" => ".dct",
        _ => ".fpt"
    };

    private static string? ReadMemo(FileStream? memoStream, int blockSize, ReadOnlySpan<byte> pointer, Encoding encoding)
    {
        if (memoStream is null || pointer.Length < 4) return null;
        var block = BinaryPrimitives.ReadUInt32LittleEndian(pointer);
        if (block == 0) return null;
        var offset = (long)block * blockSize;
        if (offset < 0 || offset + 8 > memoStream.Length) return null;

        Span<byte> memoHeader = stackalloc byte[8];
        memoStream.Position = offset;
        if (memoStream.Read(memoHeader) != memoHeader.Length) return null;
        var memoType = BinaryPrimitives.ReadUInt32BigEndian(memoHeader[..4]);
        var memoLength = BinaryPrimitives.ReadUInt32BigEndian(memoHeader[4..]);
        if (memoType != 1 || memoLength == 0) return null;
        if (memoLength > int.MaxValue || offset + 8L + memoLength > memoStream.Length) return null;
        var length = (int)memoLength;
        var bytes = new byte[length];
        var totalRead = 0;
        while (totalRead < length)
        {
            var read = memoStream.Read(bytes, totalRead, length - totalRead);
            if (read == 0) return null;
            totalRead += read;
        }
        return encoding.GetString(bytes).TrimEnd('\0', ' ', '\u001A');
    }

    private static string DecodeField(char type, ReadOnlySpan<byte> bytes, Encoding encoding)
    {
        switch (type)
        {
            case 'I' or '+':
                return bytes.Length == 4 ? BinaryPrimitives.ReadInt32LittleEndian(bytes).ToString(CultureInfo.InvariantCulture) : string.Empty;
            case 'B' or 'O':
                if (bytes.Length == 8)
                {
                    var number = BitConverter.Int64BitsToDouble(BinaryPrimitives.ReadInt64LittleEndian(bytes));
                    return double.IsFinite(number) ? number.ToString("G", CultureInfo.InvariantCulture) : string.Empty;
                }
                return string.Empty;
            case 'Y':
                return bytes.Length == 8 ? (BinaryPrimitives.ReadInt64LittleEndian(bytes) / 10000m).ToString(CultureInfo.InvariantCulture) : string.Empty;
            case 'G' or 'P' or 'Q' or 'W':
                return string.Empty;
            default:
                return encoding.GetString(bytes).Trim('\0', ' ', '\u001A');
        }
    }

    private sealed record DbfField(string Name, char Type, int Offset, int Length);
}
