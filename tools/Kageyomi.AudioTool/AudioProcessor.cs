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
        var bytes = File.ReadAllBytes(path);
        var channels = BitConverter.ToInt16(bytes, 22);
        var sampleRate = BitConverter.ToInt32(bytes, 24);
        var dataOffset = 12;
        var dataSize = 0;
        while (dataOffset + 8 <= bytes.Length)
        {
            var id = Encoding.ASCII.GetString(bytes, dataOffset, 4);
            var size = BitConverter.ToInt32(bytes, dataOffset + 4);
            if (id == "data")
            {
                dataOffset += 8;
                dataSize = size;
                break;
            }
            dataOffset += 8 + size + (size & 1);
        }

        var totalSamples = dataSize / 2;
        var samples = new double[totalSamples];
        for (var i = 0; i < totalSamples; i++)
            samples[i] = BitConverter.ToInt16(bytes, dataOffset + i * 2) / 32768.0;

        var frames = channels > 0 ? totalSamples / channels : 0;
        return new AudioRuntimeSpec
        {
            Bytes = bytes.LongLength,
            Sha256 = AudioFetcher.ComputeSha256(bytes),
            DurationSeconds = Math.Round(frames / (double)sampleRate, 6),
            SampleRate = sampleRate,
            Channels = channels,
            Subtype = "PCM_16",
            RmsDb = Math.Round(ComputeRmsDb(samples), 2),
            PeakDb = Math.Round(ComputePeakDb(samples), 2)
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
