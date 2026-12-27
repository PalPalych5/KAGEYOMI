using System;
using System.Buffers;
using System.Buffers.Binary;
using System.IO;
using System.Runtime.InteropServices;

namespace Kageyomi.App.Audio;

/// <summary>
/// Минимальный декодер RIFF/WAVE PCM 16-bit (mono/stereo). Аудиоресурсы проекта
/// поставляются в этом формате; неподдерживаемые/повреждённые файлы отклоняются
/// исключением, которое перехватывается загрузчиком.
/// </summary>
internal static class WavPcmDecoder
{
    private const ushort FormatPcm = 1;

    public static PcmClip Decode(Stream stream, string id)
    {
        ArgumentNullException.ThrowIfNull(stream);
        try
        {
            return DecodeCore(stream, id);
        }
        catch (EndOfStreamException error)
        {
            throw new InvalidDataException("Truncated WAV file.", error);
        }
    }

    private static PcmClip DecodeCore(Stream stream, string id)
    {
        if (!stream.CanRead)
            throw new InvalidDataException("WAV stream is not readable.");

        Span<byte> header = stackalloc byte[12];
        stream.ReadExactly(header);
        if (!header[..4].SequenceEqual("RIFF"u8) || !header[8..12].SequenceEqual("WAVE"u8))
            throw new InvalidDataException("Not a RIFF/WAVE file.");

        ushort formatTag = 0;
        ushort channels = 0;
        uint sampleRate = 0;
        ushort blockAlign = 0;
        ushort bitsPerSample = 0;
        bool hasFormat = false;
        short[]? samples = null;
        bool canSeek = stream.CanSeek;
        Span<byte> chunkHeader = stackalloc byte[8];

        while (true)
        {
            int read = ReadChunkHeader(stream, chunkHeader);
            if (read == 0)
                break;
            if (read < chunkHeader.Length)
            {
                // Допускаем обрезанный хвост только после блока data.
                if (hasFormat && samples is not null)
                    break;
                throw new InvalidDataException("Truncated WAV chunk header.");
            }

            uint chunkSize = BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader[4..]);
            var chunkId = chunkHeader[..4];
            long chunkStart = canSeek ? stream.Position : 0;

            if (chunkId.SequenceEqual("fmt "u8))
            {
                if (hasFormat)
                    throw new InvalidDataException("Duplicate WAV fmt chunk.");
                if (chunkSize < 16 || chunkSize > 1024)
                    throw new InvalidDataException("Invalid WAV fmt chunk size.");
                if (canSeek && chunkSize > stream.Length - chunkStart)
                    throw new InvalidDataException("WAV fmt chunk exceeds stream length.");
                byte[] fmt = new byte[chunkSize];
                stream.ReadExactly(fmt);
                formatTag = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(0, 2));
                channels = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(2, 2));
                sampleRate = BinaryPrimitives.ReadUInt32LittleEndian(fmt.AsSpan(4, 4));
                blockAlign = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(12, 2));
                bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(fmt.AsSpan(14, 2));
                hasFormat = true;
            }
            else if (chunkId.SequenceEqual("data"u8))
            {
                if (samples is not null)
                    throw new InvalidDataException("Duplicate WAV data chunk.");
                if (!hasFormat)
                    throw new InvalidDataException("WAV data chunk precedes fmt chunk.");
                if (formatTag != FormatPcm)
                    throw new InvalidDataException($"Unsupported WAV format tag {formatTag}.");
                if (bitsPerSample != 16)
                    throw new InvalidDataException($"Unsupported WAV bit depth {bitsPerSample}.");
                if (channels is not (1 or 2))
                    throw new InvalidDataException($"Unsupported WAV channel count {channels}.");
                if (sampleRate is < 8000 or > 192000)
                    throw new InvalidDataException($"Unsupported WAV sample rate {sampleRate}.");
                if (blockAlign != channels * 2)
                    throw new InvalidDataException("Unexpected WAV block alignment.");
                if (chunkSize == 0 || chunkSize % blockAlign != 0 || chunkSize > 512 * 1024 * 1024)
                    throw new InvalidDataException("Invalid WAV data chunk size.");
                if (canSeek && chunkSize > stream.Length - chunkStart)
                    throw new InvalidDataException("WAV data chunk exceeds stream length.");

                int sampleCount = checked((int)(chunkSize / sizeof(short)));
                short[] decoded;
                if (canSeek)
                {
                    decoded = new short[sampleCount];
                    // Avalonia SlicedStream не переопределяет Read(Span<byte>), из-за чего
                    // ReadExactly(Span<byte>) арендует временный буфер полного размера в ArrayPool
                    // (32 МиБ LOH для 22 МиБ battle_theme.wav). Читаем порциями через Read(byte[]).
                    ReadSeekablePcm16(stream, MemoryMarshal.AsBytes(decoded.AsSpan()));
                }
                else
                {
                    // Для non-seekable потока не выделяем сразу до 512 МБ по заявленному заголовку:
                    // читаем порциями до 64 КБ, чтобы усечённый/повреждённый поток упал до большой аллокации.
                    decoded = ReadNonSeekablePcm16(stream, (int)chunkSize, sampleCount);
                }

                if (!BitConverter.IsLittleEndian)
                {
                    for (int i = 0; i < decoded.Length; i++)
                        decoded[i] = BinaryPrimitives.ReverseEndianness(decoded[i]);
                }

                samples = decoded;
            }
            else
            {
                // Пропускаем неизвестные чанки (LIST, fact, cue и т.п.).
                long skip = chunkSize + (chunkSize & 1);
                if (canSeek)
                {
                    if (skip > stream.Length - chunkStart)
                        throw new InvalidDataException("WAV chunk exceeds stream length.");
                    stream.Position = chunkStart + skip;
                }
                else
                {
                    SkipBytes(stream, skip);
                }
                continue;
            }

            long alignedSkip = chunkSize + (chunkSize & 1);
            if (canSeek)
            {
                if (alignedSkip > stream.Length - chunkStart)
                    throw new InvalidDataException("WAV chunk exceeds stream length.");
                stream.Position = chunkStart + alignedSkip;
            }
            else
            {
                SkipBytes(stream, chunkSize & 1);
            }
        }

        if (!hasFormat || samples is null)
            throw new InvalidDataException("WAV file does not contain PCM data.");

        return new PcmClip(id, samples, (int)sampleRate, channels);
    }

    private static int ReadChunkHeader(Stream stream, Span<byte> destination)
    {
        int total = 0;
        while (total < destination.Length)
        {
            int read = stream.Read(destination[total..]);
            if (read == 0)
                break;
            total += read;
        }
        return total;
    }

    private static void ReadSeekablePcm16(Stream stream, Span<byte> destination)
    {
        const int maxChunkBytes = 64 * 1024;
        int chunkLength = Math.Min(destination.Length, maxChunkBytes);
        byte[] scratch = ArrayPool<byte>.Shared.Rent(chunkLength);
        try
        {
            int offset = 0;
            while (offset < destination.Length)
            {
                int toRead = Math.Min(destination.Length - offset, chunkLength);
                int read = stream.Read(scratch, 0, toRead);
                if (read == 0)
                    throw new InvalidDataException("Truncated WAV file.");
                scratch.AsSpan(0, read).CopyTo(destination.Slice(offset, read));
                offset += read;
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(scratch);
        }
    }

    private static short[] ReadNonSeekablePcm16(Stream stream, int expectedBytes, int sampleCount)
    {
        const int maxChunkBytes = 64 * 1024;
        var scratch = new byte[Math.Min(expectedBytes, maxChunkBytes)];
        using var buffer = new MemoryStream(Math.Min(expectedBytes, maxChunkBytes));
        int remaining = expectedBytes;
        while (remaining > 0)
        {
            int toRead = Math.Min(remaining, scratch.Length);
            int read = stream.Read(scratch, 0, toRead);
            if (read == 0)
                throw new InvalidDataException("Truncated WAV file.");
            buffer.Write(scratch, 0, read);
            remaining -= read;
        }

        short[] decoded = new short[sampleCount];
        buffer.GetBuffer().AsSpan(0, expectedBytes).CopyTo(MemoryMarshal.AsBytes(decoded.AsSpan()));
        return decoded;
    }

    private static void SkipBytes(Stream stream, long count)
    {
        Span<byte> scratch = stackalloc byte[256];
        while (count > 0)
        {
            int step = (int)Math.Min(count, scratch.Length);
            stream.ReadExactly(scratch[..step]);
            count -= step;
        }
    }
}
