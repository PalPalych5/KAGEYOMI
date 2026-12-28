using System.Buffers.Binary;
using System.Text;
using Kageyomi.AudioTool;

namespace Kageyomi.AudioTool.Tests;

public sealed class AudioPipelineExtensionTests : IDisposable
{
    private readonly string _tempDir;

    public AudioPipelineExtensionTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"kgy-audiotool-ext-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public void DecodeWavReadsPcm16Pcm24AndFloat32()
    {
        var pcm16 = Path.Combine(_tempDir, "pcm16.wav");
        WriteTestWav(pcm16, 44100, 1, 16, formatTag: 1, [0.0, 0.5, -0.5, 0.25]);
        var d16 = AudioProcessor.DecodeWav(pcm16);
        Assert.Equal(44100, d16.SampleRate);
        Assert.Equal(1, d16.Channels);
        Assert.Equal(4, d16.FrameCount);
        Assert.InRange(d16.Samples[1], 0.499, 0.501);
        Assert.InRange(d16.Samples[2], -0.501, -0.499);

        var pcm24 = Path.Combine(_tempDir, "pcm24.wav");
        WriteTestWav(pcm24, 48000, 2, 24, formatTag: 1, [0.25, -0.25, 0.5, -0.5]);
        var d24 = AudioProcessor.DecodeWav(pcm24);
        Assert.Equal(48000, d24.SampleRate);
        Assert.Equal(2, d24.Channels);
        Assert.Equal(2, d24.FrameCount);
        Assert.InRange(d24.Samples[0], 0.249, 0.251);
        Assert.InRange(d24.Samples[1], -0.251, -0.249);

        var f32 = Path.Combine(_tempDir, "float32.wav");
        WriteTestWav(f32, 22050, 1, 32, formatTag: 3, [0.1, -0.4, 0.75]);
        var d32 = AudioProcessor.DecodeWav(f32);
        Assert.Equal(22050, d32.SampleRate);
        Assert.Equal(3, d32.FrameCount);
        Assert.InRange(d32.Samples[2], 0.749, 0.751);
    }

    [Fact]
    public void SliceAndFadeOutMatchExpectedLengthAndEnvelope()
    {
        var samples = Enumerable.Repeat(1.0, 1000).ToArray();
        var buf = new AudioBuffer(samples, 1000, 1);

        var sliced = AudioProcessor.Slice(buf, startSeconds: 0.25, durationSeconds: 0.5);
        Assert.Equal(500, sliced.FrameCount);

        var faded = AudioProcessor.ApplyFadeOut(sliced, seconds: 0.2);
        Assert.Equal(500, faded.FrameCount);
        Assert.Equal(1.0, faded.Samples[299], precision: 6);
        Assert.InRange(faded.Samples[400], 0.48, 0.52);
        Assert.Equal(0.0, faded.Samples[^1], precision: 6);
    }

    [Fact]
    public void PrepareFileSfxAndAmbienceAreDeterministicAndNormalized()
    {
        const int inputRate = 48000;
        var inputSamples = new double[inputRate * 2 * 2];
        for (var i = 0; i < inputRate * 2; i++)
        {
            var s = 0.25 * Math.Sin(2.0 * Math.PI * 440.0 * i / inputRate);
            inputSamples[i * 2] = s;
            inputSamples[i * 2 + 1] = -s * 0.5;
        }

        var inputPath = Path.Combine(_tempDir, "src.wav");
        WriteTestWav(inputPath, inputRate, 2, 16, formatTag: 1, inputSamples);

        var sfxOut1 = Path.Combine(_tempDir, "sfx1.wav");
        var sfxOut2 = Path.Combine(_tempDir, "sfx2.wav");
        var sfxPrep = new AudioPrepSpec
        {
            Type = "sfx",
            SampleRate = 44100,
            Channels = 1,
            PeakDb = -3.0,
            MaxPeakDb = -1.0,
            MaxDurationSeconds = 0.5,
            FadeOutSeconds = 0.1
        };

        var r1 = AudioProcessor.PrepareFile(inputPath, sfxOut1, sfxPrep);
        var r2 = AudioProcessor.PrepareFile(inputPath, sfxOut2, sfxPrep);
        Assert.Equal(r1.Sha256, r2.Sha256);
        Assert.Equal(44100, r1.SampleRate);
        Assert.Equal(1, r1.Channels);
        Assert.InRange(r1.DurationSeconds, 0.49, 0.51);
        Assert.InRange(r1.PeakDb, -3.05, -2.95);

        var ambOut = Path.Combine(_tempDir, "amb.wav");
        var ambPrep = new AudioPrepSpec
        {
            Type = "ambience",
            SampleRate = 22050,
            Channels = 1,
            TargetRmsDb = -28.0,
            MaxPeakDb = -1.5,
            LoopFadeSeconds = 0.25,
            StartSeconds = 0.2,
            DurationSeconds = 1.2
        };

        var rAmb = AudioProcessor.PrepareFile(inputPath, ambOut, ambPrep);
        Assert.Equal(22050, rAmb.SampleRate);
        Assert.Equal(1, rAmb.Channels);
        Assert.InRange(rAmb.DurationSeconds, 0.94, 0.96);
        Assert.InRange(rAmb.RmsDb, -28.05, -27.95);
    }

    [Fact]
    public async Task CheckCc0ManifestVerifiesAll20BuiltInAudioFiles()
    {
        var exitCode = await Program.Main(["check-cc0"]);
        Assert.Equal(0, exitCode);
    }

    private static void WriteTestWav(
        string path,
        int sampleRate,
        ushort channels,
        ushort bitsPerSample,
        ushort formatTag,
        double[] samples)
    {
        var bytesPerSample = bitsPerSample / 8;
        var dataSize = samples.Length * bytesPerSample;
        var blockAlign = (ushort)(channels * bytesPerSample);
        var byteRate = sampleRate * blockAlign;

        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        using var bw = new BinaryWriter(fs, Encoding.ASCII);
        bw.Write("RIFF"u8);
        bw.Write(36 + dataSize);
        bw.Write("WAVE"u8);
        bw.Write("fmt "u8);
        bw.Write(16);
        bw.Write(formatTag);
        bw.Write(channels);
        bw.Write(sampleRate);
        bw.Write(byteRate);
        bw.Write(blockAlign);
        bw.Write(bitsPerSample);
        bw.Write("data"u8);
        bw.Write(dataSize);

        Span<byte> scratch = stackalloc byte[4];
        foreach (var sample in samples)
        {
            switch (formatTag, bitsPerSample)
            {
                case (1, 16):
                    BinaryPrimitives.WriteInt16LittleEndian(scratch, (short)Math.Clamp(Math.Round(sample * 32767.0), short.MinValue, short.MaxValue));
                    bw.Write(scratch[..2]);
                    break;
                case (1, 24):
                    var i24 = (int)Math.Clamp(Math.Round(sample * 8388607.0), -8388608, 8388607);
                    scratch[0] = (byte)(i24 & 0xFF);
                    scratch[1] = (byte)((i24 >> 8) & 0xFF);
                    scratch[2] = (byte)((i24 >> 16) & 0xFF);
                    bw.Write(scratch[..3]);
                    break;
                case (3, 32):
                    BinaryPrimitives.WriteSingleLittleEndian(scratch, (float)sample);
                    bw.Write(scratch[..4]);
                    break;
                default:
                    throw new NotSupportedException();
            }
        }
    }
}
