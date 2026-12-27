using Kageyomi.AudioTool;

namespace Kageyomi.AudioTool.Tests;

public sealed class AudioProcessorTests : IDisposable
{
    private string? _tempDir;

    private string TempDir
    {
        get
        {
            if (_tempDir is null)
            {
                _tempDir = Path.Combine(Path.GetTempPath(), $"kageyomi-audioproc-tests-{Guid.NewGuid():N}");
                Directory.CreateDirectory(_tempDir);
            }
            return _tempDir;
        }
    }

    public void Dispose()
    {
        if (_tempDir is not null && Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void ConvertChannels_ConvertsMonoToStereoAndBack()
    {
        var mono = new AudioBuffer([0.2, -0.4, 0.6], 44100, 1);
        var stereo = AudioProcessor.ConvertChannels(mono, 2);
        Assert.Equal(2, stereo.Channels);
        Assert.Equal([0.2, 0.2, -0.4, -0.4, 0.6, 0.6], stereo.Samples);

        var back = AudioProcessor.ConvertChannels(stereo, 1);
        Assert.Equal(1, back.Channels);
        Assert.Equal(mono.FrameCount, back.FrameCount);
        for (var i = 0; i < mono.Samples.Length; i++)
            Assert.Equal(mono.Samples[i], back.Samples[i], precision: 12);
    }

    [Fact]
    public void Resample_Converts44100To22050And48000To44100()
    {
        var src44 = Sine(44100, 440.0, durationSeconds: 0.2);
        var dst22 = AudioProcessor.Resample(src44, 22050);
        Assert.Equal(22050, dst22.SampleRate);
        Assert.InRange(dst22.FrameCount, src44.FrameCount / 2 - 2, src44.FrameCount / 2 + 2);

        var src48 = Sine(48000, 440.0, durationSeconds: 0.2);
        var dst44 = AudioProcessor.Resample(src48, 44100);
        Assert.Equal(44100, dst44.SampleRate);
        Assert.InRange(dst44.FrameCount, (int)(src48.FrameCount * (44100.0 / 48000.0)) - 2, (int)(src48.FrameCount * (44100.0 / 48000.0)) + 2);
    }

    [Fact]
    public void ApplyLoopCrossfade_ShortensBufferByFadeLength()
    {
        var src = Sine(1000, 50.0, durationSeconds: 1.0);
        var faded = AudioProcessor.ApplyLoopCrossfade(src, fadeSeconds: 0.2);
        Assert.Equal(800, faded.FrameCount);
    }

    [Fact]
    public void TrimSilenceAndEdgeFades_RemoveLeadingAndTrailingSilence()
    {
        var samples = new double[44100];
        // Импульс в середине записи (0,2–0,3 с).
        for (var i = 8820; i < 13230; i++)
            samples[i] = 0.5 * Math.Sin(2.0 * Math.PI * 440.0 * i / 44100.0);

        var trimmed = AudioProcessor.TrimSilence(new AudioBuffer(samples, 44100, 1));
        Assert.True(trimmed.FrameCount < samples.Length / 2);

        var faded = AudioProcessor.ApplyEdgeFades(trimmed);
        Assert.Equal(0.0, faded.Samples[0], precision: 12);
        Assert.True(Math.Abs(faded.Samples[^1]) < 0.05);
    }

    [Fact]
    public void ApplyEdgeFades_AttenuatesNonZeroStereoEdgesAndPreservesInterior()
    {
        const int sampleRate = 10000;
        const int frames = 1000;
        var samples = new double[frames * 2];
        for (int i = 0; i < frames; i++)
        {
            samples[i * 2] = 0.8;
            samples[i * 2 + 1] = -0.6;
        }

        var faded = AudioProcessor.ApplyEdgeFades(new AudioBuffer(samples, sampleRate, 2));
        // Оба края должны плавно затухать на обоих каналах.
        Assert.Equal(0.0, faded.Samples[0], precision: 12);
        Assert.Equal(0.0, faded.Samples[1], precision: 12);
        Assert.True(Math.Abs(faded.Samples[^2]) < 0.01);
        Assert.True(Math.Abs(faded.Samples[^1]) < 0.01);
        // Середина буфера не тронута, каналы независимы.
        int mid = (frames / 2) * 2;
        Assert.Equal(0.8, faded.Samples[mid], precision: 12);
        Assert.Equal(-0.6, faded.Samples[mid + 1], precision: 12);
    }

    [Fact]
    public void Normalize_HitsTargetRmsAndPeakCaps()
    {
        var src = Sine(22050, 440.0, durationSeconds: 0.5, amplitude: 0.05);
        var rmsNorm = AudioProcessor.Normalize(src, targetRmsDb: -20.0, peakTargetDb: null, maxPeakDb: -1.5);
        Assert.InRange(AudioProcessor.ComputeRmsDb(rmsNorm.Samples), -20.05, -19.95);

        var peakNorm = AudioProcessor.Normalize(src, targetRmsDb: null, peakTargetDb: -3.0, maxPeakDb: -1.0);
        Assert.InRange(AudioProcessor.ComputePeakDb(peakNorm.Samples), -3.05, -2.95);
    }

    [Fact]
    public void WriteWavPcm16Atomic_IsDeterministicAndRoundTripsMetrics()
    {
        var buffer = Sine(22050, 440.0, durationSeconds: 0.25, amplitude: 0.5);
        var path1 = Path.Combine(TempDir, "out1.wav");
        var path2 = Path.Combine(TempDir, "out2.wav");

        AudioProcessor.WriteWavPcm16Atomic(path1, buffer);
        AudioProcessor.WriteWavPcm16Atomic(path2, buffer);

        var m1 = AudioProcessor.MeasureWav(path1);
        var m2 = AudioProcessor.MeasureWav(path2);
        Assert.Equal(m1.Sha256, m2.Sha256);
        Assert.Equal(m1.Bytes, m2.Bytes);
        Assert.Equal(22050, m1.SampleRate);
        Assert.Equal(1, m1.Channels);
        Assert.Equal("PCM_16", m1.Subtype);
        Assert.InRange(m1.PeakDb, -6.2, -5.9);
    }

    [Fact]
    public void Resample_AttenuatesFrequenciesAboveTargetNyquist()
    {
        // 18 кГц при входной частоте 44.1 кГц выше целевого Найквиста (11.025 кГц при 22.05 кГц).
        var highFreq = Sine(44100, 18000.0, durationSeconds: 0.25, amplitude: 0.8);
        var resampled = AudioProcessor.Resample(highFreq, 22050);

        // Отбрасываем краевые переходные процессы (по 32 сэмпла).
        var interior = resampled.Samples.AsSpan(32, resampled.Samples.Length - 64).ToArray();
        var srcRmsDb = AudioProcessor.ComputeRmsDb(highFreq.Samples);
        var dstRmsDb = AudioProcessor.ComputeRmsDb(interior);
        Assert.True(srcRmsDb - dstRmsDb > 30.0, $"Expected >30 dB attenuation, got {srcRmsDb - dstRmsDb:F1} dB.");
    }

    [Fact]
    public void Resample_PreservesDcLevelInInterior()
    {
        var dc = new AudioBuffer([.. Enumerable.Repeat(1.0, 2000)], 48000, 1);
        var resampled = AudioProcessor.Resample(dc, 44100);
        for (var i = 32; i < resampled.Samples.Length - 32; i++)
            Assert.InRange(resampled.Samples[i], 0.999, 1.001);
    }

    [Fact]
    public void DecodeMp3AndOgg_RejectCorruptData()
    {
        var badMp3 = Path.Combine(TempDir, "bad.mp3");
        File.WriteAllBytes(badMp3, "<!DOCTYPE html><html>not mp3</html>"u8.ToArray());
        Assert.ThrowsAny<Exception>(() => AudioProcessor.DecodeMp3(badMp3));

        using var badOgg = new MemoryStream("not ogg stream"u8.ToArray());
        Assert.ThrowsAny<Exception>(() => AudioProcessor.DecodeOgg(badOgg));
    }

    private static AudioBuffer Sine(int sampleRate, double freq, double durationSeconds, double amplitude = 0.5)
    {
        var frames = (int)(sampleRate * durationSeconds);
        var samples = new double[frames];
        for (var i = 0; i < frames; i++)
            samples[i] = amplitude * Math.Sin(2.0 * Math.PI * freq * i / sampleRate);
        return new AudioBuffer(samples, sampleRate, 1);
    }

    [Fact]
    public void MeasureWav_RejectsTruncatedAndMalformedFiles()
    {
        var tiny = Path.Combine(TempDir, "tiny.wav");
        File.WriteAllBytes(tiny, [1, 2, 3]);
        Assert.Throws<InvalidDataException>(() => AudioProcessor.MeasureWav(tiny));

        var badRate = Path.Combine(TempDir, "bad_rate.wav");
        var bytes = new byte[44];
        System.Text.Encoding.ASCII.GetBytes("RIFF").CopyTo(bytes, 0);
        BitConverter.GetBytes(36).CopyTo(bytes, 4);
        System.Text.Encoding.ASCII.GetBytes("WAVE").CopyTo(bytes, 8);
        System.Text.Encoding.ASCII.GetBytes("fmt ").CopyTo(bytes, 12);
        BitConverter.GetBytes(16).CopyTo(bytes, 16);
        BitConverter.GetBytes((short)1).CopyTo(bytes, 20);
        BitConverter.GetBytes((short)2).CopyTo(bytes, 22);
        BitConverter.GetBytes(0).CopyTo(bytes, 24); // некорректная частота sampleRate = 0
        BitConverter.GetBytes((short)16).CopyTo(bytes, 34);
        System.Text.Encoding.ASCII.GetBytes("data").CopyTo(bytes, 36);
        BitConverter.GetBytes(0).CopyTo(bytes, 40);
        File.WriteAllBytes(badRate, bytes);
        Assert.Throws<InvalidDataException>(() => AudioProcessor.MeasureWav(badRate));
    }

    [Fact]
    public void Normalize_HandlesSilenceWithoutNaNOrClipping()
    {
        var silence = new AudioBuffer(new double[1000], 44100, 1);
        var normalized = AudioProcessor.Normalize(silence, targetRmsDb: -16.0, peakTargetDb: null, maxPeakDb: -1.0);
        Assert.All(normalized.Samples, s => Assert.Equal(0.0, s));
    }

    [Fact]
    public void Normalize_RespectsMaxPeakCeiling()
    {
        var quiet = Sine(44100, 440.0, durationSeconds: 0.1, amplitude: 0.05);
        var normalized = AudioProcessor.Normalize(quiet, targetRmsDb: 0.0, peakTargetDb: null, maxPeakDb: -3.0);
        var maxPeakDb = AudioProcessor.ComputePeakDb(normalized.Samples);
        Assert.InRange(maxPeakDb, -3.1, -2.9);
    }
}
