using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using NLayer;
using NVorbis;

namespace Kageyomi.AudioTool;

internal sealed record AudioBuffer(double[] Samples, int SampleRate, int Channels)
{
    public int FrameCount => Channels > 0 ? Samples.Length / Channels : 0;
}

internal static class AudioProcessor
{
    public static AudioRuntimeSpec PrepareEntry(AudioAssetEntry entry, string sourcePath, string outputDir)
    {
        var buffer = DecodeSource(entry.Source, sourcePath);
        buffer = ConvertChannels(buffer, entry.Prep.Channels);
        buffer = Resample(buffer, entry.Prep.SampleRate);

        if (entry.Prep.Type == "music_loop")
        {
            buffer = ApplyLoopCrossfade(buffer, entry.Prep.LoopFadeSeconds ?? 0.0);
            buffer = Normalize(
                buffer,
                targetRmsDb: entry.Prep.TargetRmsDb,
                peakTargetDb: null,
                maxPeakDb: entry.Prep.MaxPeakDb ?? -1.5);
        }
        else if (entry.Prep.Type == "sfx")
        {
            buffer = TrimSilence(buffer);
            buffer = ApplyEdgeFades(buffer);
            buffer = Normalize(
                buffer,
                targetRmsDb: null,
                peakTargetDb: entry.Prep.PeakDb,
                maxPeakDb: entry.Prep.MaxPeakDb ?? -1.0);
        }
        else
        {
            throw new InvalidDataException($"Unknown preparation type: '{entry.Prep.Type}'.");
        }

        var outputPath = Path.Combine(outputDir, entry.Output.Replace('/', Path.DirectorySeparatorChar));
        WriteWavPcm16Atomic(outputPath, buffer);
        return MeasureWav(outputPath);
    }

    public static AudioRuntimeSpec PrepareFile(string inputPath, string outputPath, AudioPrepSpec prep)
    {
        if (!File.Exists(inputPath))
            throw new FileNotFoundException($"Input audio file not found: {inputPath}", inputPath);
        if (prep.Channels <= 0)
            throw new ArgumentOutOfRangeException(nameof(prep), prep.Channels, "Target channel count must be positive.");
        if (prep.SampleRate <= 0)
            throw new ArgumentOutOfRangeException(nameof(prep), prep.SampleRate, "Target sample rate must be positive.");

        var buffer = DecodeFile(inputPath);
        if ((prep.StartSeconds ?? 0.0) > 0.0 || prep.DurationSeconds.HasValue)
            buffer = Slice(buffer, prep.StartSeconds ?? 0.0, prep.DurationSeconds);

        buffer = ConvertChannels(buffer, prep.Channels);
        buffer = Resample(buffer, prep.SampleRate);

        switch (prep.Type)
        {
            case "music" or "music_loop" or "ambience":
                if ((prep.LoopFadeSeconds ?? 0.0) > 0.0)
                    buffer = ApplyLoopCrossfade(buffer, prep.LoopFadeSeconds!.Value);
                buffer = Normalize(
                    buffer,
                    targetRmsDb: prep.TargetRmsDb,
                    peakTargetDb: null,
                    maxPeakDb: prep.MaxPeakDb ?? -1.5);
                break;
            case "sfx":
                buffer = TrimSilence(buffer);
                if (prep.MaxDurationSeconds is { } maxDuration && maxDuration > 0.0)
                {
                    var maxFrames = (int)(buffer.SampleRate * maxDuration);
                    if (buffer.FrameCount > maxFrames)
                    {
                        var clipped = new double[maxFrames * buffer.Channels];
                        Array.Copy(buffer.Samples, clipped, clipped.Length);
                        buffer = buffer with { Samples = clipped };
                        if ((prep.FadeOutSeconds ?? 0.0) > 0.0)
                            buffer = ApplyFadeOut(buffer, prep.FadeOutSeconds!.Value);
                    }
                }
                buffer = ApplyEdgeFades(buffer);
                buffer = Normalize(
                    buffer,
                    targetRmsDb: prep.TargetRmsDb,
                    peakTargetDb: prep.PeakDb,
                    maxPeakDb: prep.MaxPeakDb ?? -1.0);
                break;
            default:
                throw new InvalidDataException($"Unknown preparation type: '{prep.Type}'. Expected sfx, ambience, music, or music_loop.");
        }

        WriteWavPcm16Atomic(outputPath, buffer);
        return MeasureWav(outputPath);
    }

    internal static AudioBuffer DecodeFile(string path)
    {
        var ext = Path.GetExtension(path);
        if (string.Equals(ext, ".wav", StringComparison.OrdinalIgnoreCase))
            return DecodeWav(path);
        if (string.Equals(ext, ".mp3", StringComparison.OrdinalIgnoreCase))
            return DecodeMp3(path);
        if (string.Equals(ext, ".ogg", StringComparison.OrdinalIgnoreCase))
        {
            using var fs = File.OpenRead(path);
            return DecodeOgg(fs);
        }

        throw new NotSupportedException($"Unsupported audio input format '{ext}' for '{path}'. Supported formats: .wav, .mp3, .ogg.");
    }

    internal static AudioBuffer DecodeWav(string path)
    {
        using var fs = File.OpenRead(path);
        var fileLength = fs.Length;
        if (fileLength < 44)
            throw new InvalidDataException($"WAV file is too short ({fileLength} bytes): {path}");

        Span<byte> header = stackalloc byte[12];
        fs.ReadExactly(header);
        if (!header[..4].SequenceEqual("RIFF"u8) || !header[8..12].SequenceEqual("WAVE"u8))
            throw new InvalidDataException($"Not a RIFF/WAVE file: {path}");

        ushort formatTag = 0;
        ushort channels = 0;
        int sampleRate = 0;
        ushort bitsPerSample = 0;
        bool hasFmt = false;
        long dataOffset = 0;
        int dataSize = 0;
        bool hasData = false;
        Span<byte> chunkHeader = stackalloc byte[8];
        Span<byte> fmtScratch = stackalloc byte[256];

        while (fs.Position + 8 <= fileLength)
        {
            fs.ReadExactly(chunkHeader);
            var id = chunkHeader[..4];
            uint rawSize = BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader[4..]);
            long chunkStart = fs.Position;
            if (rawSize > int.MaxValue || rawSize > fileLength - chunkStart)
                throw new InvalidDataException($"WAV chunk exceeds file length: {path}");

            int size = (int)rawSize;
            if (id.SequenceEqual("fmt "u8))
            {
                if (size < 16)
                    throw new InvalidDataException($"Invalid WAV fmt chunk size ({size}): {path}");
                Span<byte> fmt = size <= fmtScratch.Length ? fmtScratch[..size] : new byte[size];
                fs.ReadExactly(fmt);
                formatTag = BinaryPrimitives.ReadUInt16LittleEndian(fmt[..2]);
                channels = BinaryPrimitives.ReadUInt16LittleEndian(fmt.Slice(2, 2));
                sampleRate = BinaryPrimitives.ReadInt32LittleEndian(fmt.Slice(4, 4));
                bitsPerSample = BinaryPrimitives.ReadUInt16LittleEndian(fmt.Slice(14, 2));

                if (formatTag == 0xFFFE && size >= 40)
                {
                    // WAVE_FORMAT_EXTENSIBLE: SubFormat GUID starts at offset 24 (first 2 bytes are format code).
                    formatTag = BinaryPrimitives.ReadUInt16LittleEndian(fmt.Slice(24, 2));
                }

                hasFmt = true;
            }
            else if (id.SequenceEqual("data"u8))
            {
                dataOffset = chunkStart;
                dataSize = size;
                hasData = true;
            }

            long alignedNext = chunkStart + rawSize + (rawSize & 1);
            if (alignedNext > fileLength)
                throw new InvalidDataException($"WAV chunk padding exceeds file length: {path}");
            fs.Position = alignedNext;
        }

        if (!hasFmt || !hasData)
            throw new InvalidDataException($"WAV file is missing fmt or data chunk: {path}");
        if (channels == 0 || sampleRate <= 0)
            throw new InvalidDataException($"Invalid WAV format (channels={channels}, sampleRate={sampleRate}): {path}");

        int bytesPerSample = bitsPerSample / 8;
        if (bitsPerSample % 8 != 0 || bytesPerSample <= 0)
            throw new InvalidDataException($"Unsupported WAV bit depth ({bitsPerSample}): {path}");
        if (dataSize % bytesPerSample != 0)
            throw new InvalidDataException($"Invalid WAV data size ({dataSize}) for {bitsPerSample}-bit samples: {path}");

        var totalSamples = dataSize / bytesPerSample;
        var samples = new double[totalSamples];
        var raw = new byte[dataSize];
        fs.Position = dataOffset;
        fs.ReadExactly(raw);

        switch (formatTag, bitsPerSample)
        {
            case (1, 16):
                for (var i = 0; i < totalSamples; i++)
                    samples[i] = BinaryPrimitives.ReadInt16LittleEndian(raw.AsSpan(i * 2, 2)) / 32768.0;
                break;
            case (1, 24):
                for (var i = 0; i < totalSamples; i++)
                {
                    var o = i * 3;
                    var value = raw[o] | (raw[o + 1] << 8) | (raw[o + 2] << 16);
                    if ((value & 0x800000) != 0)
                        value |= unchecked((int)0xFF000000);
                    samples[i] = value / 8388608.0;
                }
                break;
            case (1, 32):
                for (var i = 0; i < totalSamples; i++)
                    samples[i] = BinaryPrimitives.ReadInt32LittleEndian(raw.AsSpan(i * 4, 4)) / 2147483648.0;
                break;
            case (3, 32):
                for (var i = 0; i < totalSamples; i++)
                    samples[i] = BinaryPrimitives.ReadSingleLittleEndian(raw.AsSpan(i * 4, 4));
                break;
            default:
                throw new InvalidDataException(
                    $"Unsupported WAV encoding (formatTag=0x{formatTag:X4}, bitsPerSample={bitsPerSample}): {path}");
        }

        return new AudioBuffer(samples, sampleRate, channels);
    }

    internal static AudioBuffer Slice(AudioBuffer buffer, double startSeconds, double? durationSeconds)
    {
        var frames = buffer.FrameCount;
        var startFrame = Math.Clamp((int)Math.Round(startSeconds * buffer.SampleRate), 0, frames);
        var endFrame = durationSeconds.HasValue
            ? Math.Clamp((int)Math.Round((startSeconds + durationSeconds.Value) * buffer.SampleRate), startFrame, frames)
            : frames;
        var outFrames = endFrame - startFrame;
        var dst = new double[outFrames * buffer.Channels];
        if (outFrames > 0)
            Array.Copy(buffer.Samples, startFrame * buffer.Channels, dst, 0, dst.Length);
        return buffer with { Samples = dst };
    }

    internal static AudioBuffer ApplyFadeOut(AudioBuffer buffer, double seconds)
    {
        if (seconds <= 0.0 || buffer.FrameCount == 0)
            return buffer;

        var frames = buffer.FrameCount;
        var fadeFrames = Math.Min(frames, (int)(buffer.SampleRate * seconds));
        if (fadeFrames <= 0)
            return buffer;

        var dst = (double[])buffer.Samples.Clone();
        var denom = fadeFrames > 1 ? fadeFrames - 1 : 1;
        for (var f = 0; f < fadeFrames; f++)
        {
            var angle = (f / (double)denom) * (Math.PI / 2.0);
            var c = Math.Cos(angle);
            var gain = c * c;
            var baseIdx = (frames - fadeFrames + f) * buffer.Channels;
            for (var ch = 0; ch < buffer.Channels; ch++)
                dst[baseIdx + ch] *= gain;
        }

        return buffer with { Samples = dst };
    }

    internal static AudioBuffer DecodeSource(AudioSourceSpec source, string sourcePath)
    {
        if (source.Kind == "itch_free_pack")
        {
            var member = source.ArchiveMember
                ?? throw new InvalidDataException("Missing archiveMember in manifest.");
            using var archive = ZipFile.OpenRead(sourcePath);
            var zipEntry = archive.GetEntry(member)
                ?? throw new InvalidDataException($"Archive does not contain '{member}'.");
            using var stream = zipEntry.Open();
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            ms.Position = 0;
            return DecodeOgg(ms);
        }

        return DecodeMp3(sourcePath);
    }

    internal static AudioBuffer DecodeMp3(string path)
    {
        using var fs = File.OpenRead(path);
        using var mpeg = new MpegFile(fs);
        var channels = mpeg.Channels;
        var sampleRate = mpeg.SampleRate;
        var samples = new List<double>();
        var chunk = new float[8192 * Math.Max(1, channels)];
        int read;
        while ((read = mpeg.ReadSamples(chunk, 0, chunk.Length)) > 0)
        {
            for (var i = 0; i < read; i++)
                samples.Add(chunk[i]);
        }

        return new AudioBuffer([.. samples], sampleRate, channels);
    }

    internal static AudioBuffer DecodeOgg(Stream stream)
    {
        using var reader = new VorbisReader(stream, closeOnDispose: false);
        var channels = reader.Channels;
        var sampleRate = reader.SampleRate;
        var samples = new List<double>();
        var chunk = new float[8192 * Math.Max(1, channels)];
        int read;
        while ((read = reader.ReadSamples(chunk, 0, chunk.Length)) > 0)
        {
            for (var i = 0; i < read; i++)
                samples.Add(chunk[i]);
        }

        return new AudioBuffer([.. samples], sampleRate, channels);
    }

    internal static AudioBuffer ConvertChannels(AudioBuffer buffer, int targetChannels)
    {
        if (buffer.Channels == targetChannels)
            return buffer;

        var frames = buffer.FrameCount;
        var dst = new double[frames * targetChannels];
        if (targetChannels == 1)
        {
            for (var f = 0; f < frames; f++)
            {
                double sum = 0;
                var baseIdx = f * buffer.Channels;
                for (var c = 0; c < buffer.Channels; c++)
                    sum += buffer.Samples[baseIdx + c];
                dst[f] = sum / buffer.Channels;
            }
        }
        else if (buffer.Channels == 1)
        {
            for (var f = 0; f < frames; f++)
            {
                var v = buffer.Samples[f];
                var baseIdx = f * targetChannels;
                for (var c = 0; c < targetChannels; c++)
                    dst[baseIdx + c] = v;
            }
        }
        else
        {
            var copy = Math.Min(buffer.Channels, targetChannels);
            for (var f = 0; f < frames; f++)
            {
                var srcIdx = f * buffer.Channels;
                var dstIdx = f * targetChannels;
                for (var c = 0; c < copy; c++)
                    dst[dstIdx + c] = buffer.Samples[srcIdx + c];
                for (var c = copy; c < targetChannels; c++)
                    dst[dstIdx + c] = buffer.Samples[srcIdx];
            }
        }

        return new AudioBuffer(dst, buffer.SampleRate, targetChannels);
    }

    /// <summary>
    /// Детерминированный полифазный Kaiser-windowed sinc ресемплер (IEEE-754 double).
    /// Соответствует принципу scipy.signal.resample_poly (up/down через НОД).
    /// </summary>
    internal static AudioBuffer Resample(AudioBuffer buffer, int targetRate)
    {
        if (buffer.SampleRate == targetRate || buffer.FrameCount == 0)
            return buffer with { SampleRate = targetRate };

        var gcd = Gcd(buffer.SampleRate, targetRate);
        var up = targetRate / gcd;
        var down = buffer.SampleRate / gcd;
        const int halfSpan = 16; // радиус в единицах входных сэмплов
        const double beta = 5.0;
        var ratio = Math.Min(1.0, up / (double)down);
        var fc = 0.45 * ratio; // циклов на входной сэмпл (чуть ниже Найквиста)
        var i0Beta = BesselI0(beta);

        var srcFrames = buffer.FrameCount;
        var channels = buffer.Channels;
        var dstFrames = (int)Math.Ceiling((double)srcFrames * up / down);
        var dst = new double[dstFrames * channels];

        var phases = new double[up][];
        for (var p = 0; p < up; p++)
        {
            var frac = p / (double)up;
            var coeffs = new double[2 * halfSpan + 1];
            double sum = 0;
            for (var k = -halfSpan; k <= halfSpan; k++)
            {
                var d = k - frac;
                var winArg = d / halfSpan;
                var w = Math.Abs(winArg) <= 1.0
                    ? BesselI0(beta * Math.Sqrt(Math.Max(0.0, 1.0 - winArg * winArg))) / i0Beta
                    : 0.0;
                var h = 2.0 * fc * Sinc(2.0 * fc * d) * w;
                coeffs[k + halfSpan] = h;
                sum += h;
            }
            if (Math.Abs(sum) > 1e-12)
            {
                var scale = 1.0 / sum;
                for (var k = 0; k < coeffs.Length; k++)
                    coeffs[k] *= scale;
            }
            phases[p] = coeffs;
        }

        for (var n = 0; n < dstFrames; n++)
        {
            var num = (long)n * down;
            var center = (int)(num / up);
            var phase = (int)(num % up);
            var coeffs = phases[phase];

            for (var c = 0; c < channels; c++)
            {
                double acc = 0;
                for (var k = -halfSpan; k <= halfSpan; k++)
                {
                    var srcIdx = center + k;
                    if ((uint)srcIdx < (uint)srcFrames)
                        acc += buffer.Samples[srcIdx * channels + c] * coeffs[k + halfSpan];
                }
                dst[n * channels + c] = acc;
            }
        }

        return new AudioBuffer(dst, targetRate, channels);
    }

    internal static AudioBuffer ApplyLoopCrossfade(AudioBuffer buffer, double fadeSeconds)
    {
        var fadeFrames = (int)Math.Round(buffer.SampleRate * fadeSeconds);
        var frames = buffer.FrameCount;
        if (fadeFrames <= 0 || fadeFrames * 2 >= frames)
            return buffer;

        var channels = buffer.Channels;
        var outFrames = frames - fadeFrames;
        var dst = new double[outFrames * channels];
        Array.Copy(buffer.Samples, dst, outFrames * channels);

        for (var f = 0; f < fadeFrames; f++)
        {
            var t = f / (double)fadeFrames;
            var headGain = Math.Sin(t * Math.PI / 2.0);
            var tailGain = Math.Cos(t * Math.PI / 2.0);
            var headIdx = f * channels;
            var tailIdx = (frames - fadeFrames + f) * channels;
            for (var c = 0; c < channels; c++)
                dst[headIdx + c] = buffer.Samples[headIdx + c] * headGain + buffer.Samples[tailIdx + c] * tailGain;
        }

        return new AudioBuffer(dst, buffer.SampleRate, channels);
    }

    internal static AudioBuffer TrimSilence(AudioBuffer buffer)
    {
        var peak = ComputePeak(buffer.Samples);
        if (peak <= 0.0)
            return buffer;

        var threshold = peak * Math.Pow(10.0, -60.0 / 20.0);
        var frames = buffer.FrameCount;
        var channels = buffer.Channels;
        var first = -1;
        var last = -1;
        for (var f = 0; f < frames; f++)
        {
            var frameMax = 0.0;
            var baseIdx = f * channels;
            for (var c = 0; c < channels; c++)
            {
                var a = Math.Abs(buffer.Samples[baseIdx + c]);
                if (a > frameMax) frameMax = a;
            }
            if (frameMax > threshold)
            {
                if (first < 0) first = f;
                last = f;
            }
        }

        if (first < 0)
            return buffer;

        var padStart = (int)(buffer.SampleRate * 0.004);
        var padEnd = (int)(buffer.SampleRate * 0.015);
        var start = Math.Max(0, first - padStart);
        var end = Math.Min(frames, last + padEnd);
        var outFrames = end - start;
        var dst = new double[outFrames * channels];
        Array.Copy(buffer.Samples, start * channels, dst, 0, dst.Length);
        return new AudioBuffer(dst, buffer.SampleRate, channels);
    }

    internal static AudioBuffer ApplyEdgeFades(AudioBuffer buffer)
    {
        var frames = buffer.FrameCount;
        if (frames == 0)
            return buffer;

        var channels = buffer.Channels;
        var dst = (double[])buffer.Samples.Clone();
        var fadeIn = Math.Min(frames, Math.Max(1, (int)(buffer.SampleRate * 0.002)));
        var fadeOut = Math.Min(frames, Math.Max(1, (int)(buffer.SampleRate * 0.025)));

        for (var f = 0; f < fadeIn; f++)
        {
            var gain = f / (double)fadeIn;
            var baseIdx = f * channels;
            for (var c = 0; c < channels; c++)
                dst[baseIdx + c] *= gain;
        }

        for (var f = 0; f < fadeOut; f++)
        {
            var gain = 1.0 - f / (double)fadeOut;
            var baseIdx = (frames - fadeOut + f) * channels;
            for (var c = 0; c < channels; c++)
                dst[baseIdx + c] *= gain;
        }

        return new AudioBuffer(dst, buffer.SampleRate, channels);
    }

    internal static AudioBuffer Normalize(
        AudioBuffer buffer,
        double? targetRmsDb,
        double? peakTargetDb,
        double maxPeakDb = -1.0)
    {
        var dst = (double[])buffer.Samples.Clone();
        if (targetRmsDb.HasValue)
        {
            var gain = Math.Pow(10.0, (targetRmsDb.Value - ComputeRmsDb(dst)) / 20.0);
            Scale(dst, gain);
        }
        if (peakTargetDb.HasValue)
        {
            var gain = Math.Pow(10.0, (peakTargetDb.Value - ComputePeakDb(dst)) / 20.0);
            Scale(dst, gain);
        }
        var currentPeakDb = ComputePeakDb(dst);
        if (currentPeakDb > maxPeakDb)
        {
            var gain = Math.Pow(10.0, (maxPeakDb - currentPeakDb) / 20.0);
            Scale(dst, gain);
        }

        return new AudioBuffer(dst, buffer.SampleRate, buffer.Channels);
    }

    internal static void WriteWavPcm16Atomic(string outputPath, AudioBuffer buffer)
    {
        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tmp = outputPath + ".tmp";
        var dataBytes = buffer.Samples.Length * 2;
        var blockAlign = (short)(buffer.Channels * 2);
        var byteRate = buffer.SampleRate * blockAlign;

        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        using (var bw = new BinaryWriter(fs, Encoding.ASCII))
        {
            bw.Write("RIFF"u8);
            bw.Write(36 + dataBytes);
            bw.Write("WAVE"u8);
            bw.Write("fmt "u8);
            bw.Write(16);
            bw.Write((short)1); // PCM
            bw.Write((short)buffer.Channels);
            bw.Write(buffer.SampleRate);
            bw.Write(byteRate);
            bw.Write(blockAlign);
            bw.Write((short)16);
            bw.Write("data"u8);
            bw.Write(dataBytes);

            for (var i = 0; i < buffer.Samples.Length; i++)
            {
                var scaled = Math.Clamp(buffer.Samples[i], -1.0, 1.0) * 32767.0;
                var pcm = (short)Math.Clamp(Math.Round(scaled, MidpointRounding.ToEven), short.MinValue, short.MaxValue);
                bw.Write(pcm);
            }
        }

        File.Move(tmp, outputPath, overwrite: true);
    }

    internal static AudioRuntimeSpec MeasureWav(string path)
    {
        using var fs = File.OpenRead(path);
        var fileLength = fs.Length;
        if (fileLength < 44)
            throw new InvalidDataException($"WAV file is too short ({fileLength} bytes).");

        Span<byte> header = stackalloc byte[12];
        fs.ReadExactly(header);
        if (!header[..4].SequenceEqual("RIFF"u8) || !header[8..12].SequenceEqual("WAVE"u8))
            throw new InvalidDataException("Not a RIFF/WAVE file.");

        short channels = 0;
        int sampleRate = 0;
        short bitsPerSample = 0;
        bool hasFmt = false;
        long dataOffset = 0;
        int dataSize = 0;
        bool hasData = false;
        Span<byte> chunkHeader = stackalloc byte[8];
        Span<byte> fmtScratch = stackalloc byte[256];

        while (fs.Position + 8 <= fileLength)
        {
            fs.ReadExactly(chunkHeader);
            var id = chunkHeader[..4];
            uint rawSize = BinaryPrimitives.ReadUInt32LittleEndian(chunkHeader[4..]);
            long chunkStart = fs.Position;
            if (rawSize > int.MaxValue || rawSize > fileLength - chunkStart)
                throw new InvalidDataException("WAV chunk exceeds file length.");

            int size = (int)rawSize;
            if (id.SequenceEqual("fmt "u8))
            {
                if (size < 16)
                    throw new InvalidDataException("Invalid WAV fmt chunk size.");
                Span<byte> fmt = size <= fmtScratch.Length ? fmtScratch[..size] : new byte[size];
                fs.ReadExactly(fmt);
                channels = BinaryPrimitives.ReadInt16LittleEndian(fmt.Slice(2, 2));
                sampleRate = BinaryPrimitives.ReadInt32LittleEndian(fmt.Slice(4, 4));
                bitsPerSample = BinaryPrimitives.ReadInt16LittleEndian(fmt.Slice(14, 2));
                hasFmt = true;
            }
            else if (id.SequenceEqual("data"u8))
            {
                dataOffset = chunkStart;
                dataSize = size;
                hasData = true;
            }

            long alignedNext = chunkStart + rawSize + (rawSize & 1);
            if (alignedNext > fileLength)
                throw new InvalidDataException("WAV chunk padding exceeds file length.");
            fs.Position = alignedNext;
        }

        if (!hasFmt || !hasData)
            throw new InvalidDataException("WAV file is missing fmt or data chunk.");
        if (channels <= 0)
            throw new InvalidDataException($"Invalid WAV channel count: {channels}.");
        if (sampleRate <= 0)
            throw new InvalidDataException($"Invalid WAV sample rate: {sampleRate}.");
        if (bitsPerSample != 16)
            throw new InvalidDataException($"Unsupported WAV bit depth: {bitsPerSample}.");
        if (dataSize < 0 || dataSize % 2 != 0)
            throw new InvalidDataException($"Invalid WAV data size: {dataSize}.");

        var totalSamples = dataSize / 2;
        fs.Position = dataOffset;
        double sumSq = 0;
        double peak = 0;
        var buffer = new byte[81920];
        int remaining = dataSize;
        while (remaining > 0)
        {
            int toRead = Math.Min(remaining, buffer.Length);
            int read = fs.Read(buffer, 0, toRead);
            if (read == 0)
                throw new InvalidDataException("Unexpected end of WAV data chunk.");
            int usable = read & ~1;
            for (var i = 0; i < usable; i += 2)
            {
                double s = BinaryPrimitives.ReadInt16LittleEndian(buffer.AsSpan(i, 2)) / 32768.0;
                sumSq += s * s;
                double abs = Math.Abs(s);
                if (abs > peak)
                    peak = abs;
            }
            remaining -= usable;
            if (read != usable)
            {
                // Keep alignment if a stream ever returned an odd byte count.
                fs.Position -= (read - usable);
            }
        }

        var rmsDb = totalSamples == 0 ? -240.0 : 20.0 * Math.Log10(Math.Max(1e-12, Math.Sqrt(sumSq / totalSamples)));
        var peakDb = peak <= 0 ? -240.0 : 20.0 * Math.Log10(Math.Max(1e-12, peak));
        var frames = totalSamples / channels;
        return new AudioRuntimeSpec
        {
            Bytes = fileLength,
            Sha256 = AudioFetcher.ComputeSha256File(path),
            DurationSeconds = Math.Round(frames / (double)sampleRate, 6),
            SampleRate = sampleRate,
            Channels = channels,
            Subtype = "PCM_16",
            RmsDb = Math.Round(rmsDb, 2),
            PeakDb = Math.Round(peakDb, 2)
        };
    }

    internal static double ComputeRmsDb(double[] samples)
    {
        if (samples.Length == 0)
            return -240.0;
        double sumSq = 0;
        for (var i = 0; i < samples.Length; i++)
            sumSq += samples[i] * samples[i];
        return 20.0 * Math.Log10(Math.Max(1e-12, Math.Sqrt(sumSq / samples.Length)));
    }

    internal static double ComputePeak(double[] samples)
    {
        double peak = 0;
        for (var i = 0; i < samples.Length; i++)
        {
            var a = Math.Abs(samples[i]);
            if (a > peak) peak = a;
        }
        return peak;
    }

    internal static double ComputePeakDb(double[] samples) =>
        20.0 * Math.Log10(Math.Max(1e-12, ComputePeak(samples)));

    private static void Scale(double[] samples, double gain)
    {
        for (var i = 0; i < samples.Length; i++)
            samples[i] *= gain;
    }

    private static int Gcd(int a, int b)
    {
        while (b != 0)
        {
            var t = a % b;
            a = b;
            b = t;
        }
        return a;
    }

    private static double Sinc(double x) =>
        Math.Abs(x) < 1e-12 ? 1.0 : Math.Sin(Math.PI * x) / (Math.PI * x);

    private static double BesselI0(double x)
    {
        var ax = Math.Abs(x);
        if (ax < 3.75)
        {
            var y = x / 3.75;
            y *= y;
            return 1.0 + y * (3.5156229 + y * (3.0899424 + y * (1.2067492
                + y * (0.2659732 + y * (0.0360768 + y * 0.0045813)))));
        }
        var z = 3.75 / ax;
        return (Math.Exp(ax) / Math.Sqrt(ax)) * (0.39894228 + z * (0.01328592
            + z * (0.00225319 + z * (-0.00157565 + z * (0.00916281
            + z * (-0.02057706 + z * (0.02635537 + z * (-0.01647633 + z * 0.00392377))))))));
    }
}
