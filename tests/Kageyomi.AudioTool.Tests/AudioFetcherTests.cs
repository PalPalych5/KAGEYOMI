using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json;
using Kageyomi.AudioTool;

namespace Kageyomi.AudioTool.Tests;

public sealed class AudioFetcherTests : IDisposable
{
    private readonly string _tempDir;
    private readonly string _sourceDir;

    public AudioFetcherTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), $"kageyomi-audiotool-tests-{Guid.NewGuid():N}");
        _sourceDir = Path.Combine(_tempDir, "source");
        Directory.CreateDirectory(_sourceDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
            Directory.Delete(_tempDir, recursive: true);
    }

    [Fact]
    public async Task ValidCachedHttpSource_IsReusedWithoutNetwork()
    {
        var payload = "cached-mp3-bytes"u8.ToArray();
        var file = Path.Combine(_sourceDir, "test.mp3");
        await File.WriteAllBytesAsync(file, payload, TestContext.Current.CancellationToken);

        var entry = MakeHttpEntry("https://example.invalid/primary.mp3", payload);
        var requests = 0;
        using var client = new HttpClient(new StubHandler(_ =>
        {
            requests++;
            return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
        }));
        using var fetcher = new AudioFetcher(client, (_, _) => Task.CompletedTask, TextWriter.Null);

        var result = await fetcher.EnsureHttpSourceAsync(entry, _sourceDir, TestContext.Current.CancellationToken);

        Assert.Equal(file, result);
        Assert.Equal(0, requests);
    }

    [Fact]
    public async Task FailedRedownload_PreservesExistingCacheAndLeavesNoTempFiles()
    {
        var file = Path.Combine(_sourceDir, "test.mp3");
        var previous = "previous-cache-content"u8.ToArray();
        await File.WriteAllBytesAsync(file, previous, TestContext.Current.CancellationToken);

        var entry = MakeHttpEntry("https://example.invalid/primary.mp3", "expected"u8.ToArray());
        var log = new StringWriter();
        using var client = new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent("<!DOCTYPE html><html><title>One moment, please...</title><body>Nope</body></html>"u8.ToArray())
            }));
        using var fetcher = new AudioFetcher(client, (_, _) => Task.CompletedTask, log);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fetcher.EnsureHttpSourceAsync(entry, _sourceDir, TestContext.Current.CancellationToken));

        Assert.Contains("after 3 attempt(s)", ex.Message);
        Assert.Contains("unexpected size", ex.Message);
        Assert.Contains("Received HTML", ex.Message);
        Assert.Contains("blocking automated downloads", ex.Message);
        Assert.Contains("One moment, please...", ex.Message);
        Assert.Equal(previous, await File.ReadAllBytesAsync(file, TestContext.Current.CancellationToken));
        Assert.Single(Directory.GetFiles(_sourceDir));
        Assert.Contains("Cached source test.mp3 is invalid", log.ToString());
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task RetryableHttpErrors_UseExponentialBackoff(HttpStatusCode code)
    {
        var entry = MakeHttpEntry("https://example.invalid/audio.mp3", "expected"u8.ToArray());
        var delays = new List<TimeSpan>();
        var requests = 0;
        using var client = new HttpClient(new StubHandler(_ =>
        {
            requests++;
            return new HttpResponseMessage(code)
            {
                Content = new StringContent("temporary failure")
            };
        }));
        using var fetcher = new AudioFetcher(client, (d, _) =>
        {
            delays.Add(d);
            return Task.CompletedTask;
        }, TextWriter.Null);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fetcher.EnsureHttpSourceAsync(entry, _sourceDir, TestContext.Current.CancellationToken));

        Assert.Equal(3, requests);
        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)], delays);
    }

    [Fact]
    public async Task Diagnostics_RedactSensitiveQueryParameters()
    {
        var entry = MakeHttpEntry("https://example.invalid/download?token=top-secret-value&X-Amz-Signature=sig123", "x"u8.ToArray());
        var log = new StringWriter();
        using var client = new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)));
        using var fetcher = new AudioFetcher(client, (_, _) => Task.CompletedTask, log);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fetcher.EnsureHttpSourceAsync(entry, _sourceDir, TestContext.Current.CancellationToken));

        var text = log.ToString();
        Assert.DoesNotContain("top-secret-value", text);
        Assert.DoesNotContain("sig123", text);
        Assert.Contains("?<redacted>", text);
    }

    [Fact]
    public void RedactUrl_HidesTokensAndPreservesSafeQueries()
    {
        Assert.Equal(
            "https://example.invalid/dl?<redacted>",
            AudioFetcher.RedactUrl("https://example.invalid/dl?token=secret"));
        Assert.Equal(
            "https://stock.st-mahoroba.com/en/?sdm_process_download=1&download_id=919",
            AudioFetcher.RedactUrl("https://stock.st-mahoroba.com/en/?sdm_process_download=1&download_id=919"));
    }

    [Fact]
    public void ItchUrlValidation_AcceptsOnlyTrustedHosts()
    {
        using (var ok1 = JsonDocument.Parse("""{"url":"https://wafusoundworks.itch.io/download/123"}"""))
            Assert.Equal("https://wafusoundworks.itch.io/download/123", AudioFetcher.ExtractItchUrl(ok1.RootElement, "download_url", 1));

        using (var ok2 = JsonDocument.Parse("""{"url":"https://itchio-mirror.cb031a832f44726753d6267436f3b414.r2.cloudflarestorage.com/file?X-Amz-Signature=abc"}"""))
            Assert.Contains("r2.cloudflarestorage.com", AudioFetcher.ExtractItchUrl(ok2.RootElement, "file", 1));

        var badPayloads = new[]
        {
            "[]",
            "{}",
            """{"url":""}""",
            """{"url":123}""",
            """{"url":"ftp://wafusoundworks.itch.io/file"}""",
            """{"url":"https://evil.example/file"}""",
            """{"url":"https://user:pass@wafusoundworks.itch.io/file"}"""
        };
        foreach (var json in badPayloads)
        {
            using var doc = JsonDocument.Parse(json);
            Assert.Throws<FetchException>(() => AudioFetcher.ExtractItchUrl(doc.RootElement, "file", 1));
        }
    }

    [Fact]
    public void CachedItchArchive_RejectsCorruptZipAndMissingMember()
    {
        var zipPath = Path.Combine(_sourceDir, "corrupt.zip");
        File.WriteAllBytes(zipPath, "not-a-zip"u8.ToArray());
        var source = new AudioSourceSpec
        {
            Kind = "itch_free_pack",
            FileName = "corrupt.zip",
            ArchiveMember = "OGG/Stingers/Cue_Otsukare_01.ogg",
            Sha256 = new string('0', 64)
        };
        var (ok, details) = AudioFetcher.CheckCachedItchSource(zipPath, source);
        Assert.False(ok);
        Assert.NotEmpty(details);

        var emptyZip = Path.Combine(_sourceDir, "empty.zip");
        using (var archive = ZipFile.Open(emptyZip, ZipArchiveMode.Create))
        {
            var e = archive.CreateEntry("other.txt");
            using var w = new StreamWriter(e.Open());
            w.Write("hello");
        }
        var (ok2, details2) = AudioFetcher.CheckCachedItchSource(emptyZip, source);
        Assert.False(ok2);
        Assert.Contains("missing member", details2);
    }

    [Fact]
    public void ValidateResponseMetadata_RejectsSizeMismatch()
    {
        var diag = new FetchDiagnostics(1, 200, "https://example.invalid/a.mp3", "audio/mpeg", 100, 50, "abc");
        Assert.Throws<FetchException>(() => AudioFetcher.ValidateResponseMetadata(diag, expectedBytes: 50));

        var diag2 = new FetchDiagnostics(1, 200, "https://example.invalid/a.mp3", "audio/mpeg", 50, 50, "abc");
        Assert.Throws<FetchException>(() => AudioFetcher.ValidateResponseMetadata(diag2, expectedBytes: 60));
    }

    [Fact]
    public async Task FallbackUrl_IsUsedAfterPrimaryHtmlFailure()
    {
        var entry = MakeHttpEntry("https://example.invalid/primary?id=11", ValidMp3);
        entry.Source.FallbackUrls = ["https://example.invalid/direct.mp3"];
        var requests = new List<string>();
        var delays = new List<TimeSpan>();
        var log = new StringWriter();
        using var client = new HttpClient(new StubHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            requests.Add(url);
            if (url.Contains("primary", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new ByteArrayContent("<!DOCTYPE html><html><title>Blocked</title><body>Denied</body></html>"u8.ToArray())
                };
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(ValidMp3)
            };
        }));
        using var fetcher = new AudioFetcher(client, (d, _) =>
        {
            delays.Add(d);
            return Task.CompletedTask;
        }, log);

        var result = await fetcher.EnsureHttpSourceAsync(entry, _sourceDir, TestContext.Current.CancellationToken);

        Assert.Equal(ValidMp3, await File.ReadAllBytesAsync(result, TestContext.Current.CancellationToken));
        Assert.Equal(4, requests.Count); // 3 попытки основного URL + 1 резервного.
        Assert.Equal([TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2)], delays);
        Assert.Contains("Fallback source succeeded", log.ToString());
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task Http429And503_RetryThenSucceed(HttpStatusCode code)
    {
        var entry = MakeHttpEntry("https://example.invalid/audio.mp3", ValidMp3);
        var requests = 0;
        var delays = new List<TimeSpan>();
        using var client = new HttpClient(new StubHandler(_ =>
        {
            requests++;
            return requests == 1
                ? new HttpResponseMessage(code)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(ValidMp3) };
        }));
        using var fetcher = new AudioFetcher(client, (d, _) =>
        {
            delays.Add(d);
            return Task.CompletedTask;
        }, TextWriter.Null);

        var result = await fetcher.EnsureHttpSourceAsync(entry, _sourceDir, TestContext.Current.CancellationToken);

        Assert.Equal(ValidMp3, await File.ReadAllBytesAsync(result, TestContext.Current.CancellationToken));
        Assert.Equal(2, requests);
        Assert.Equal([TimeSpan.FromSeconds(1)], delays);
    }

    [Fact]
    public async Task InterruptedDownload_RetriesAndPublishesValidFile()
    {
        var entry = MakeHttpEntry("https://example.invalid/drop.mp3", ValidMp3);
        var requests = 0;
        using var client = new HttpClient(new StubHandler(_ =>
        {
            requests++;
            if (requests == 1)
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StreamContent(new FailingStream(ValidMp3, ValidMp3.Length / 2))
                };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(ValidMp3) };
        }));
        using var fetcher = new AudioFetcher(client, (_, _) => Task.CompletedTask, TextWriter.Null);

        var result = await fetcher.EnsureHttpSourceAsync(entry, _sourceDir, TestContext.Current.CancellationToken);

        Assert.Equal(ValidMp3, await File.ReadAllBytesAsync(result, TestContext.Current.CancellationToken));
        Assert.Equal(2, requests);
    }

    [Fact]
    public async Task WrongSizeAndSha256Mismatch_RejectedOnValidMp3()
    {
        var wrongSize = MakeHttpEntry("https://example.invalid/s.mp3", ValidMp3);
        wrongSize.Source.Bytes = ValidMp3.Length + 10;
        using (var client = new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(ValidMp3) })))
        using (var fetcher = new AudioFetcher(client, (_, _) => Task.CompletedTask, TextWriter.Null))
        {
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                fetcher.EnsureHttpSourceAsync(wrongSize, _sourceDir, TestContext.Current.CancellationToken));
            Assert.Contains("unexpected size", ex.Message);
            Assert.DoesNotContain("Received HTML", ex.Message);
        }

        var wrongSha = MakeHttpEntry("https://example.invalid/h.mp3", ValidMp3);
        wrongSha.Source.Sha256 = new string('0', 64);
        using (var client = new HttpClient(new StubHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(ValidMp3) })))
        using (var fetcher = new AudioFetcher(client, (_, _) => Task.CompletedTask, TextWriter.Null))
        {
            var ex = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                fetcher.EnsureHttpSourceAsync(wrongSha, _sourceDir, TestContext.Current.CancellationToken));
            Assert.Contains("SHA-256 mismatch", ex.Message);
        }

        Assert.Empty(Directory.GetFiles(_sourceDir));
    }

    [Fact]
    public async Task MissingContentLengthAndContentType_AcceptedWithValidSha()
    {
        var entry = MakeHttpEntry("https://example.invalid/nohdr.mp3", ValidMp3);
        using var client = new HttpClient(new StubHandler(_ =>
        {
            var resp = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StreamContent(new MemoryStream(ValidMp3))
            };
            resp.Content.Headers.ContentLength = null;
            resp.Content.Headers.ContentType = null;
            return resp;
        }));
        using var fetcher = new AudioFetcher(client, (_, _) => Task.CompletedTask, TextWriter.Null);

        var result = await fetcher.EnsureHttpSourceAsync(entry, _sourceDir, TestContext.Current.CancellationToken);
        Assert.Equal(ValidMp3, await File.ReadAllBytesAsync(result, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task ItchFlow_RetriesAfterInvalidJsonAndCorruptZip_ThenPublishesValidArchive()
    {
        var validZip = MakeItchZip(ValidOgg);
        var entry = MakeItchEntry(validZip, ValidOgg);
        var dlUrlCalls = 0;
        var fileCalls = 0;
        var zipCalls = 0;

        using var client = new HttpClient(new StubHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.EndsWith("/purchase", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""<input name="csrf_token" value="tok123" />""")
                };
            if (url.EndsWith("/download_url", StringComparison.Ordinal))
            {
                dlUrlCalls++;
                return dlUrlCalls == 1
                    ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("not-json") }
                    : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"url":"https://wafusoundworks.itch.io/dl/1"}""") };
            }
            if (url == "https://wafusoundworks.itch.io/dl/1")
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent($"""<div class="upload"><div class="upload_inner">{entry.Source.FileName}<a data-upload_id="99">Download</a></div></div>""")
                };
            if (url.Contains("/file/99", StringComparison.Ordinal))
            {
                fileCalls++;
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"url":"https://itchio-mirror.abc123.r2.cloudflarestorage.com/pack.zip?X-Amz-Signature=secret"}""")
                };
            }
            zipCalls++;
            var payload = zipCalls == 1 ? "corrupt-zip"u8.ToArray() : validZip;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(payload) };
        }));
        using var fetcher = new AudioFetcher(client, (_, _) => Task.CompletedTask, TextWriter.Null);

        var result = await fetcher.EnsureItchSourceAsync(entry, _sourceDir, TestContext.Current.CancellationToken);

        Assert.Equal(validZip, await File.ReadAllBytesAsync(result, TestContext.Current.CancellationToken));
        Assert.Equal(3, dlUrlCalls);
        Assert.Equal(2, fileCalls);
        Assert.Equal(2, zipCalls);
    }

    [Fact]
    public async Task ItchFlow_ExhaustedCorruptArchive_DoesNotPublishFile()
    {
        var validZip = MakeItchZip(ValidOgg);
        var entry = MakeItchEntry(validZip, ValidOgg);

        using var client = new HttpClient(new StubHandler(req =>
        {
            var url = req.RequestUri!.ToString();
            if (url.EndsWith("/purchase", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""<input name="csrf_token" value="tok" />""") };
            if (url.EndsWith("/download_url", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"url":"https://wafusoundworks.itch.io/dl/1"}""") };
            if (url == "https://wafusoundworks.itch.io/dl/1")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent($"""<div class="upload">{entry.Source.FileName}<a data-upload_id="99">Download</a></div></div>""") };
            if (url.Contains("/file/99", StringComparison.Ordinal))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"url":"https://itchio-mirror.abc123.r2.cloudflarestorage.com/pack.zip"}""") };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent("not-a-zip"u8.ToArray()) };
        }));
        using var fetcher = new AudioFetcher(client, (_, _) => Task.CompletedTask, TextWriter.Null);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            fetcher.EnsureItchSourceAsync(entry, _sourceDir, TestContext.Current.CancellationToken));
        Assert.Empty(Directory.GetFiles(_sourceDir));
    }

    private static byte[] MakeItchZip(byte[] ogg)
    {
        using var ms = new MemoryStream();
        using (var archive = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry("OGG/Stingers/Cue_Otsukare_01.ogg");
            using var s = entry.Open();
            s.Write(ogg, 0, ogg.Length);
        }
        return ms.ToArray();
    }

    private static AudioAssetEntry MakeItchEntry(byte[] zip, byte[] ogg) => new()
    {
        Output = "Stingers/match_victory.wav",
        Kind = "sfx",
        Source = new AudioSourceSpec
        {
            Kind = "itch_free_pack",
            Title = "Test Pack",
            PackUrl = "https://wafusoundworks.itch.io/test-pack",
            DownloadUrl = "https://wafusoundworks.itch.io/test-pack",
            FileName = "test_pack.zip",
            ArchiveBytes = zip.Length,
            ArchiveMember = "OGG/Stingers/Cue_Otsukare_01.ogg",
            ArchiveMemberBytes = ogg.Length,
            Sha256 = AudioFetcher.ComputeSha256(ogg)
        }
    };

    private static readonly byte[] ValidMp3 = Convert.FromBase64String(
        "SUQzBAAAAAAAIlRTU0UAAAAOAAADTGF2ZjYzLjEuMTAyAAAAAAAAAAAAAAD/4zjAAAAAAAAAAAAASW5mbwAAAA8AAAAEAAADGAB0dHR0dHR0dHR0dHR0dHR0dHR0dHR0dHSioqKioqKioqKioqKioqKioqKioqKioqKi0dHR0dHR0dHR0dHR0dHR0dHR0dHR0dHR0f////////////////////////////////8AAAAATGF2YzYzLjEuAAAAAAAAAAAAAAAAJARAAAAAAAAAAxjt/kgQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAD/4yjEAB0wqohfTwAAC5tyUAB+/fv379/e9IDx48ePKUu/fv37/fhskEv4X4DuAtgQwwzjrejx48BCsHz+UOfKB/o9+sHDmIAffWDgYyAPvrAhzQD/KO78HwcBAEAQBAHwfB8HwICAIAgGAfB8H5QEAxv/8HwfAgIAgCDgOD4PvqBBACEYbEgYErU0NTP///3/4yjEDh/iOpx5mkAA/sZdmJO1//+H3qdTJ0ThDAMK+wcMQ3luXm4Yqxg6AqAqULC3/4ByDDHsQQag1KFhZRX//wJhwYEAdniOKCpQsLKpMM3///RhdnpRj3KrDNKrs3///55FGPY9KHB8SnT3/wIg+BEHwJ//+g+BEHwIg+BFgFANF4wGAwGA4BdOG5Jf47z/4yjEESG7Mv5ZjYECdAmojH+47gtQ3dfgEwj8T6I5HAO5Fktf4ckLjFhEcjgGSFJEH//8dos0gg7hlifJEcknCS///xyifJEgJcJIgRfLRAS4W////yBF8tEBLhbIEZlQipgVyaM/////IgMqQwiYyxHkQGVIwiYyxHkQGVJQg4yxKkxBTUUzLjEwMKqqqqr/4yjEDQAAA0gBwAAAqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqqo=");

    private static readonly byte[] ValidOgg = Convert.FromBase64String(
        "T2dnUwACAAAAAAAAAAAcLD11AAAAAKdDhfUBHgF2b3JiaXMAAAAAAUAfAAAAAAAAcGIAAAAAAACZAU9nZ1MAAAAAAAAAAAAAHCw9dQEAAACf59BWC1r///////////+1A3ZvcmJpczQAAABYaXBoLk9yZyBsaWJWb3JiaXMgSSAyMDIwMDcwNCAoUmVkdWNpbmcgRW52aXJvbm1lbnQpAQAAABIAAABFTkNPREVSPWxpYnNuZGZpbGUBBXZvcmJpcxJCQ1YBAAABAAxSFCElGVNKYwiVUlIpBR1jUFtHHWPUOUYhZBBTiEkZpXtPKpVYSsgRUlgpRR1TTFNJlVKWKUUdYxRTSCFT1jFloXMUS4ZJCSVsTa50FkvomWOWMUYdY85aSp1j1jFFHWNSUkmhcxg6ZiVkFDpGxehifDA6laJCKL7H3lLpLYWKW4q91xpT6y2EGEtpwQhhc+211dxKasUYY4wxxsXiUyiC0JBVAAABAABABAFCQ1YBAAoAAMJQDEVRgNCQVQBABgCAABRFcRTHcRxHkiTLAkJDVgEAQAAAAgAAKI7hKJIjSZJkWZZlWZameZaouaov+64u667t6roOhIasBADIAAAYhiGH3knMkFOQSSYpVcw5CKH1DjnlFGTSUsaYYoxRzpBTDDEFMYbQKYUQ1E45pQwiCENInWTOIEs96OBi5zgQGrIiAIgCAACMQYwhxpBzDEoGIXKOScggRM45KZ2UTEoorbSWSQktldYi55yUTkompbQWUsuklNZCKwUAAAQ4AAAEWAiFhqwIAKIAABCDkFJIKcSUYk4xh5RSjinHkFLMOcWYcowx6CBUzDHIHIRIKcUYc0455iBkDCrmHIQMMgEAAAEOAAABFkKhISsCgDgBAIMkaZqlaaJoaZooeqaoqqIoqqrleabpmaaqeqKpqqaquq6pqq5seZ5peqaoqp4pqqqpqq5rqqrriqpqy6ar2rbpqrbsyrJuu7Ks256qyrapurJuqq5tu7Js664s27rkearqmabreqbpuqrr2rLqurLtmabriqor26bryrLryratyrKua6bpuqKr2q6purLtyq5tu7Ks+6br6rbqyrquyrLu27au+7KtC7vourauyq6uq7Ks67It67Zs20LJ81TVM03X9UzTdVXXtW3VdW1bM03XNV1XlkXVdWXVlXVddWVb90zTdU1XlWXTVWVZlWXddmVXl0XXtW1Vln1ddWVfl23d92VZ133TdXVblWXbV2VZ92Vd94VZt33dU1VbN11X103X1X1b131htm3fF11X11XZ1oVVlnXf1n1lmHWdMLqurqu27OuqLOu+ruvGMOu6MKy6bfyurQvDq+vGseu+rty+j2rbvvDqtjG8um4cu7Abv+37xrGpqm2brqvrpivrumzrvm/runGMrqvrqiz7uurKvm/ruvDrvi8Mo+vquirLurDasq/Lui4Mu64bw2rbwu7aunDMsi4Mt+8rx68LQ9W2heHVdaOr28ZvC8PSN3a+AACAAQcAgAATykChISsCgDgBAAYhCBVjECrGIIQQUgohpFQxBiFjDkrGHJQQSkkhlNIqxiBkjknIHJMQSmiplNBKKKWlUEpLoZTWUmotptRaDKG0FEpprZTSWmopttRSbBVjEDLnpGSOSSiltFZKaSlzTErGoKQOQiqlpNJKSa1lzknJoKPSOUippNJSSam1UEproZTWSkqxpdJKba3FGkppLaTSWkmptdRSba21WiPGIGSMQcmck1JKSamU0lrmnJQOOiqZg5JKKamVklKsmJPSQSglg4xKSaW1kkoroZTWSkqxhVJaa63VmFJLNZSSWkmpxVBKa621GlMrNYVQUgultBZKaa21VmtqLbZQQmuhpBZLKjG1FmNtrcUYSmmtpBJbKanFFluNrbVYU0s1lpJibK3V2EotOdZaa0ot1tJSjK21mFtMucVYaw0ltBZKaa2U0lpKrcXWWq2hlNZKKrGVklpsrdXYWow1lNJiKSm1kEpsrbVYW2w1ppZibLHVWFKLMcZYc0u11ZRai621WEsrNcYYa2415VIAAMCAAwBAgAlloNCQlQBAFAAAYAxjjEFoFHLMOSmNUs45JyVzDkIIKWXOQQghpc45CKW01DkHoZSUQikppRRbKCWl1losAACgwAEAIMAGTYnFAQoNWQkARAEAIMYoxRiExiClGIPQGKMUYxAqpRhzDkKlFGPOQcgYc85BKRljzkEnJYQQQimlhBBCKKWUAgAAChwAAAJs0JRYHKDQkBUBQBQAAGAMYgwxhiB0UjopEYRMSielkRJaCylllkqKJcbMWomtxNhICa2F1jJrJcbSYkatxFhiKgAA7MABAOzAQig0ZCUAkAcAQBijFGPOOWcQYsw5CCE0CDHmHIQQKsaccw5CCBVjzjkHIYTOOecghBBC55xzEEIIoYMQQgillNJBCCGEUkrpIIQQQimldBBCCKGUUgoAACpwAAAIsFFkc4KRoEJDVgIAeQAAgDFKOSclpUYpxiCkFFujFGMQUmqtYgxCSq3FWDEGIaXWYuwgpNRajLV2EFJqLcZaQ0qtxVhrziGl1mKsNdfUWoy15tx7ai3GWnPOuQAA3AUHALADG0U2JxgJKjRkJQCQBwBAIKQUY4w5h5RijDHnnENKMcaYc84pxhhzzjnnFGOMOeecc4wx55xzzjnGmHPOOeecc84556CDkDnnnHPQQeicc845CCF0zjnnHIQQCgAAKnAAAAiwUWRzgpGgQkNWAgDhAACAMZRSSimllFJKqKOUUkoppZRSAiGllFJKKaWUUkoppZRSSimllFJKKaWUUkoppZRSSimllFJKKaWUUkoppZRSSimllFJKKaWUUkoppZRSSimllFJKKaWUUkoppZRSSimllFJKKaWUUkoppZRSSimllFJKKaWUUkoppZRSSimVUkoppZRSSimllFJKKaUAIN8KBwD/BxtnWEk6KxwNLjRkJQAQDgAAGMMYhIw5JyWlhjEIpXROSkklNYxBKKVzElJKKYPQWmqlpNJSShmElGILIZWUWgqltFZrKam1lFIoKcUaS0qppdYy5ySkklpLrbaYOQelpNZaaq3FEEJKsbXWUmuxdVJSSa211lptLaSUWmstxtZibCWlllprqcXWWkyptRZbSy3G1mJLrcXYYosxxhoLAOBucACASLBxhpWks8LR4EJDVgIAIQEABDJKOeecgxBCCCFSijHnoIMQQgghREox5pyDEEIIIYSMMecghBBCCKGUkDHmHIQQQgghhFI65yCEUEoJpZRSSucchBBCCKWUUkoJIYQQQiillFJKKSGEEEoppZRSSiklhBBCKKWUUkoppYQQQiillFJKKaWUEEIopZRSSimllBJCCKGUUkoppZRSQgillFJKKaWUUkooIYRSSimllFJKCSWUUkoppZRSSikhlFJKKaWUUkoppQAAgAMHAIAAI+gko8oibDThwgMQAAAAAgACTACBAYKCUQgChBEIAAAAAAAIAPgAAEgKgIiIaOYMDhASFBYYGhweICIkAAAAAAAAAAAAAAAABE9nZ1MABIACAAAAAAAAHCw9dQIAAADzR4ZmBBcVFSqCkplZ4RUA/NNkAAAgpEh4pdydXk89EYqTmXM3XgHAd1UAAACAkMK5yB7SAIaTmfXGKwBQFQAAAKZZzBrNljZDB3LIUGPBKwDMe/cBCAYAQtToaHXMK3t8MwG7x5iNx+NxZmZm5qOf5EmeBA==");

    private sealed class FailingStream(byte[] data, int failAt) : Stream
    {
        private int _pos;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => data.Length;
        public override long Position { get => _pos; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_pos >= failAt)
                throw new IOException("Simulated connection drop");
            var toCopy = Math.Min(count, failAt - _pos);
            Array.Copy(data, _pos, buffer, offset, toCopy);
            _pos += toCopy;
            return toCopy;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static AudioAssetEntry MakeHttpEntry(string url, byte[] expectedBytes) => new()
    {
        Output = "Music/test.wav",
        Kind = "music",
        Source = new AudioSourceSpec
        {
            Kind = "http",
            Title = "Test Track",
            DownloadUrl = url,
            FileName = "test.mp3",
            Format = "mp3",
            Bytes = expectedBytes.Length,
            Sha256 = AudioFetcher.ComputeSha256(expectedBytes)
        }
    };

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(handler(request));
    }

    [Fact]
    public void ValidateItchArchive_RejectsOversizedZipEntry()
    {
        var zipPath = Path.Combine(_tempDir, "oversized.zip");
        using (var archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
        {
            var entry = archive.CreateEntry("track.ogg");
            using var s = entry.Open();
            var big = new byte[4096];
            s.Write(big, 0, big.Length);
        }

        var source = new AudioSourceSpec
        {
            Kind = "itch_free",
            Title = "Oversized",
            FileName = "oversized.zip",
            Format = "ogg",
            ArchiveMember = "track.ogg",
            ArchiveMemberBytes = 128,
            Sha256 = new string('0', 64)
        };
        var diag = new FetchDiagnostics(1, 200, "https://example.invalid/oversized.zip", "application/zip", null, new FileInfo(zipPath).Length, "test", null);
        var ex = Assert.Throws<FetchException>(() => AudioFetcher.ValidateItchArchive(zipPath, diag, source));
        Assert.Contains("size limit", ex.Message, StringComparison.OrdinalIgnoreCase);
    }
}
