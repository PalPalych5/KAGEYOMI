using System;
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
        Span<byte> chunkHeader = stackalloc byte[8];

        while (true)
        {
            int read = stream.Read(chunkHeader);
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
            long chunkStart = stream.Position;

            if (chunkId.SequenceEqual("fmt "u8))
            {
                if (chunkSize < 16 || chunkSize > 1024)
                    throw new InvalidDataException("Invalid WAV fmt chunk size.");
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

                int sampleCount = checked((int)(chunkSize / sizeof(short)));
                short[] decoded = new short[sampleCount];
                stream.ReadExactly(MemoryMarshal.AsBytes(decoded.AsSpan()));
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
                long next = chunkStart + chunkSize + (chunkSize & 1);
                if (next > stream.Length && stream.CanSeek)
                    throw new InvalidDataException("WAV chunk exceeds stream length.");
                if (stream.CanSeek)
                    stream.Position = next;
                else
                    SkipBytes(stream, chunkSize + (chunkSize & 1));
                continue;
            }

            long alignedEnd = chunkStart + chunkSize + (chunkSize & 1);
            if (alignedEnd > stream.Length && stream.CanSeek)
                throw new InvalidDataException("WAV chunk exceeds stream length.");
            if (stream.CanSeek)
                stream.Position = alignedEnd;
            else
                SkipBytes(stream, chunkSize & 1);
        }

        if (!hasFormat || samples is null)
            throw new InvalidDataException("WAV file does not contain PCM data.");

        return new PcmClip(id, samples, (int)sampleRate, channels);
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
