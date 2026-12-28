using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using SkiaSharp;

namespace Kageyomi.AssetTool;

internal static class PngMetadata
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
    private static readonly HashSet<string> PreservedChunkTypes = new(["sRGB", "gAMA", "cHRM", "iCCP", "pHYs", "sBIT"], StringComparer.Ordinal);

    private static readonly uint[] Crc32Table = BuildCrc32Table();

    public static Dictionary<string, byte[]> ReadPreservedChunks(string path) =>
        ReadPreservedChunks(File.ReadAllBytes(path));

    public static Dictionary<string, byte[]> ReadPreservedChunks(ReadOnlySpan<byte> data)
    {
        var chunks = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        if (data.Length < 8 || !data[..8].SequenceEqual(PngSignature))
            return chunks;

        var pos = 8;
        while (pos + 12 <= data.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(pos, 4));
            if (length < 0 || pos + 12 + length > data.Length)
                break;

            var type = Encoding.ASCII.GetString(data.Slice(pos + 4, 4));
            if (PreservedChunkTypes.Contains(type))
                chunks[type] = data.Slice(pos + 8, length).ToArray();

            pos += 12 + length;
            if (type == "IEND")
                break;
        }

        return chunks;
    }

    public static byte[] EncodePngWithChunks(SKBitmap bitmap, IReadOnlyDictionary<string, byte[]>? preservedChunks = null)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100)
            ?? throw new InvalidOperationException("SkiaSharp failed to encode PNG.");

        var raw = data.ToArray();
        if (preservedChunks is null || preservedChunks.Count == 0)
            return raw;

        return InjectPreservedChunks(raw, preservedChunks);
    }

    public static void SavePngWithChunks(SKBitmap bitmap, string outputPath, IReadOnlyDictionary<string, byte[]>? preservedChunks = null)
    {
        var bytes = EncodePngWithChunks(bitmap, preservedChunks);
        WriteBytesAtomic(outputPath, bytes);

        if (preservedChunks is { Count: > 0 })
        {
            var actual = ReadPreservedChunks(outputPath);
            if (!ChunksEqual(preservedChunks, actual))
                throw new InvalidDataException($"PNG ancillary metadata changed during save: {outputPath}");
        }
    }

    public static byte[] InjectPreservedChunks(ReadOnlySpan<byte> pngBytes, IReadOnlyDictionary<string, byte[]> chunks)
    {
        if (pngBytes.Length < 8 || !pngBytes[..8].SequenceEqual(PngSignature))
            throw new InvalidDataException("Invalid PNG signature.");

        using var ms = new MemoryStream(pngBytes.Length + 256);
        ms.Write(PngSignature);

        var pos = 8;
        var inserted = false;
        while (pos + 12 <= pngBytes.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(pngBytes.Slice(pos, 4));
            if (length < 0 || pos + 12 + length > pngBytes.Length)
                throw new InvalidDataException("Corrupt PNG chunk length.");

            var type = Encoding.ASCII.GetString(pngBytes.Slice(pos + 4, 4));
            var totalChunkBytes = 12 + length;

            if (!PreservedChunkTypes.Contains(type))
                ms.Write(pngBytes.Slice(pos, totalChunkBytes));

            if (!inserted && type == "IHDR")
            {
                foreach (var (chunkType, payload) in chunks.OrderBy(static kv => kv.Key, StringComparer.Ordinal))
                    WriteChunk(ms, chunkType, payload);
                inserted = true;
            }

            pos += totalChunkBytes;
            if (type == "IEND")
                break;
        }

        return ms.ToArray();
    }

    public static bool ChunksEqual(IReadOnlyDictionary<string, byte[]> expected, IReadOnlyDictionary<string, byte[]> actual)
    {
        if (expected.Count != actual.Count)
            return false;

        foreach (var (key, expBytes) in expected)
        {
            if (!actual.TryGetValue(key, out var actBytes) || !expBytes.AsSpan().SequenceEqual(actBytes))
                return false;
        }

        return true;
    }

    public static SKRectI? ComputeAlphaBbox(SKBitmap bitmap, byte threshold = 16)
    {
        var pixels = bitmap.GetPixelSpan();
        var stride = bitmap.RowBytes;
        int minX = bitmap.Width, minY = bitmap.Height, maxX = -1, maxY = -1;

        for (var y = 0; y < bitmap.Height; y++)
        {
            var rowStart = y * stride;
            for (var x = 0; x < bitmap.Width; x++)
            {
                if (pixels[rowStart + x * 4 + 3] >= threshold)
                {
                    if (x < minX) minX = x;
                    if (x > maxX) maxX = x;
                    if (y < minY) minY = y;
                    if (y > maxY) maxY = y;
                }
            }
        }

        return maxX < 0 ? null : new SKRectI(minX, minY, maxX + 1, maxY + 1);
    }

    public static string ComputeSha256File(string path)
    {
        using var fs = File.OpenRead(path);
        var hash = SHA256.HashData(fs);
        return Convert.ToHexStringLower(hash);
    }

    public static void WriteBytesAtomic(string outputPath, ReadOnlySpan<byte> bytes)
    {
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tempPath = $"{outputPath}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                fs.Write(bytes);
            File.Move(tempPath, outputPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempPath))
                File.Delete(tempPath);
            throw;
        }
    }

    private static void WriteChunk(Stream output, string chunkType, ReadOnlySpan<byte> payload)
    {
        Span<byte> lenBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(lenBytes, (uint)payload.Length);
        output.Write(lenBytes);

        Span<byte> typeBytes = stackalloc byte[4];
        Encoding.ASCII.GetBytes(chunkType, typeBytes);
        output.Write(typeBytes);
        output.Write(payload);

        var crc = ComputeCrc32(typeBytes, payload);
        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        output.Write(crcBytes);
    }

    private static uint ComputeCrc32(ReadOnlySpan<byte> type, ReadOnlySpan<byte> payload)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in type)
            crc = Crc32Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        foreach (var b in payload)
            crc = Crc32Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }

    private static uint[] BuildCrc32Table()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }
}
