using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using NLayer;
using NVorbis;

namespace Kageyomi.AudioTool;

internal sealed partial class AudioFetcher : IDisposable
{
    internal const int MaxAttempts = 3;
    internal const string DefaultUserAgent = "KAGEYOMI-audio-fetch/2.0 (+https://github.com/PalPalych5/KAGEYOMI)";
    private const int DownloadChunkSize = 128 * 1024;

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly TextWriter _log;

    public AudioFetcher(
        HttpClient? httpClient = null,
        Func<TimeSpan, CancellationToken, Task>? delay = null,
        TextWriter? log = null)
    {
        if (httpClient is not null)
        {
            _http = httpClient;
            _ownsHttp = false;
        }
        else
        {
            var handler = new SocketsHttpHandler
            {
                AllowAutoRedirect = true,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
                CookieContainer = new CookieContainer(),
                UseCookies = true,
                PooledConnectionLifetime = TimeSpan.FromMinutes(2)
            };
            _http = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(300)
            };
            _http.DefaultRequestHeaders.UserAgent.ParseAdd(DefaultUserAgent);
            _ownsHttp = true;
        }

        _delay = delay ?? Task.Delay;
        _log = log ?? Console.Error;
    }

    public async Task<string> EnsureSourceAsync(
        AudioAssetEntry entry,
        string sourceDir,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(sourceDir);
        return entry.Source.Kind switch
        {
            "http" => await EnsureHttpSourceAsync(entry, sourceDir, cancellationToken),
            "itch_free_pack" => await EnsureItchSourceAsync(entry, sourceDir, cancellationToken),
            _ => throw new InvalidDataException($"Unknown source kind: '{entry.Source.Kind}'.")
        };
    }

    internal async Task<string> EnsureHttpSourceAsync(
        AudioAssetEntry entry,
        string sourceDir,
        CancellationToken cancellationToken = default)
    {
        var source = entry.Source;
        var destination = Path.Combine(sourceDir, source.FileName);
        if (File.Exists(destination))
        {
            var (ok, details) = CheckCachedHttpSource(destination, source);
            if (ok)
                return destination;

            _log.WriteLine($"Cached source {source.FileName} is invalid ({details}); redownloading.");
        }

        var urls = new List<string> { source.DownloadUrl };
        if (source.FallbackUrls is not null)
        {
            foreach (var fallback in source.FallbackUrls)
            {
                if (!string.IsNullOrWhiteSpace(fallback) && !urls.Contains(fallback, StringComparer.Ordinal))
                    urls.Add(fallback);
            }
        }

        var operation = string.IsNullOrWhiteSpace(entry.Output) ? source.FileName : entry.Output;
        Console.WriteLine($"Downloading {source.Title} from {RedactUrl(urls[0])} ...");

        Exception? lastError = null;
        for (var i = 0; i < urls.Count; i++)
        {
            var url = urls[i];
            if (i > 0)
                _log.WriteLine($"Primary source failed for {operation}; trying fallback source {i}/{urls.Count - 1}: {RedactUrl(url)} ...");

            try
            {
                await RunWithRetriesAsync(operation, async (attempt, attemptToken) =>
                {
                    var tempPath = NewTempPath(destination);
                    try
                    {
                        var diag = await DownloadToFileAsync(url, tempPath, attempt, attemptToken);
                        ValidateResponseMetadata(diag, source.Bytes);
                        ValidateMp3File(tempPath, diag);
                        if (!string.Equals(diag.Sha256, source.Sha256, StringComparison.OrdinalIgnoreCase))
                            throw new FetchException(
                                $"SHA-256 mismatch; expected_sha256={source.Sha256}, {diag.Format()}",
                                retryable: true);

                        File.Move(tempPath, destination, overwrite: true);
                    }
                    finally
                    {
                        TryDeleteFile(tempPath);
                    }
                }, cancellationToken);

                if (i > 0)
                    _log.WriteLine($"Fallback source succeeded for {operation}: final_url={RedactUrl(url)}");

                return destination;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastError = ex;
                if (i >= urls.Count - 1)
                    throw;
            }
        }

        throw new InvalidOperationException($"Failed to fetch {operation}.", lastError);
    }

    internal async Task<string> EnsureItchSourceAsync(
        AudioAssetEntry entry,
        string sourceDir,
        CancellationToken cancellationToken = default)
    {
        var source = entry.Source;
        var destination = Path.Combine(sourceDir, source.FileName);
        if (File.Exists(destination))
        {
            var (ok, details) = CheckCachedItchSource(destination, source);
            if (ok)
                return destination;

            _log.WriteLine($"Cached archive {source.FileName} is invalid ({details}); redownloading.");
        }

        var operation = string.IsNullOrWhiteSpace(entry.Output) ? source.FileName : entry.Output;
        Console.WriteLine($"Downloading {source.FileName} from itch.io ...");

        await RunWithRetriesAsync(operation, async (attempt, attemptToken) =>
        {
            var tempPath = NewTempPath(destination);
            try
            {
                var diag = await DownloadItchPackAsync(source, tempPath, attempt, attemptToken);
                ValidateItchArchive(tempPath, diag, source);
                File.Move(tempPath, destination, overwrite: true);
            }
            finally
            {
                TryDeleteFile(tempPath);
            }
        }, cancellationToken);

        return destination;
    }

    private async Task<FetchDiagnostics> DownloadItchPackAsync(
        AudioSourceSpec source,
        string destination,
        int attempt,
        CancellationToken cancellationToken)
    {
        var packUrl = (source.PackUrl ?? source.DownloadUrl).TrimEnd('/');
        var purchaseUrl = packUrl + "/purchase";

        var purchaseHtml = await GetStringWithCheckAsync(purchaseUrl, cancellationToken);
        var csrfMatch = CsrfTokenRegex().Match(purchaseHtml);
        if (!csrfMatch.Success)
            csrfMatch = CsrfTokenAltRegex().Match(purchaseHtml);
        if (!csrfMatch.Success)
            throw new FetchException("itch.io CSRF token not found", retryable: true);

        var csrf = csrfMatch.Groups[1].Value;
        var downloadUrlJson = await PostFormJsonAsync(packUrl + "/download_url", csrf, purchaseUrl, packUrl, cancellationToken);
        var downloadPageUrl = ExtractItchUrl(downloadUrlJson, "download_url", attempt);

        var downloadHtml = await GetStringWithCheckAsync(downloadPageUrl, cancellationToken);
        var expectedArchiveName = !string.IsNullOrWhiteSpace(source.FileName)
            ? source.FileName
            : throw new InvalidDataException("Missing fileName for itch_free source.");
        var uploadId = ExtractUploadId(downloadHtml, expectedArchiveName)
            ?? throw new FetchException($"{expectedArchiveName} upload not found on itch.io download page", retryable: true);

        var fileJson = await PostFormJsonAsync(
            packUrl + $"/file/{uploadId}?source=game_download",
            csrf,
            downloadPageUrl,
            packUrl,
            cancellationToken);
        var signedUrl = ExtractItchUrl(fileJson, "file", attempt);

        return await DownloadToFileAsync(signedUrl, destination, attempt, cancellationToken);
    }

    private async Task<string> GetStringWithCheckAsync(string url, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _http.GetAsync(url, cancellationToken);
            var status = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode)
                throw new FetchException(
                    $"HTTP status {status}: {Sanitize(response.ReasonPhrase ?? string.Empty)}; final_url={RedactUrl(url)}",
                    retryable: IsRetryableStatus(status));

            return await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (HttpRequestException ex)
        {
            throw new FetchException($"network error: {Sanitize(ex.Message)}; final_url={RedactUrl(url)}", retryable: true, inner: ex);
        }
    }

    private async Task<JsonElement> PostFormJsonAsync(
        string url,
        string csrfToken,
        string referer,
        string packUrl,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new FormUrlEncodedContent([new KeyValuePair<string, string>("csrf_token", csrfToken)])
        };
        request.Headers.Referrer = new Uri(referer);
        var origin = new Uri(packUrl).GetLeftPart(UriPartial.Authority);
        request.Headers.TryAddWithoutValidation("Origin", origin);

        try
        {
            using var response = await _http.SendAsync(request, cancellationToken);
            var status = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode)
                throw new FetchException(
                    $"HTTP status {status}: {Sanitize(response.ReasonPhrase ?? string.Empty)}; final_url={RedactUrl(url)}",
                    retryable: IsRetryableStatus(status));

            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            using var doc = JsonDocument.Parse(text);
            return doc.RootElement.Clone();
        }
        catch (JsonException ex)
        {
            throw new FetchException($"itch.io response error: JsonException: {Sanitize(ex.Message)}", retryable: true, inner: ex);
        }
        catch (HttpRequestException ex)
        {
            throw new FetchException($"network error: {Sanitize(ex.Message)}; final_url={RedactUrl(url)}", retryable: true, inner: ex);
        }
    }

    internal async Task<FetchDiagnostics> DownloadToFileAsync(
        string url,
        string destination,
        int attempt,
        CancellationToken cancellationToken)
    {
        long bytesRead = 0;
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        try
        {
            using var response = await _http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var status = (int)response.StatusCode;
            var finalUrl = response.RequestMessage?.RequestUri?.ToString() ?? url;
            var contentType = response.Content.Headers.ContentType?.ToString();
            var contentLength = response.Content.Headers.ContentLength;

            if (status != 200)
                throw new FetchException(
                    $"HTTP status {status}: {Sanitize(response.ReasonPhrase ?? string.Empty)}; final_url={RedactUrl(finalUrl)}",
                    retryable: IsRetryableStatus(status));

            await using (var src = await response.Content.ReadAsStreamAsync(cancellationToken))
            await using (var dst = new FileStream(destination, FileMode.Create, FileAccess.Write, FileShare.None, DownloadChunkSize, useAsync: false))
            {
                var buffer = new byte[DownloadChunkSize];
                int read;
                while ((read = await src.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    await dst.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                    sha.AppendData(buffer, 0, read);
                    bytesRead += read;
                }
                await dst.FlushAsync(cancellationToken);
            }

            var hex = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            var summary = SummarizeHtmlFile(destination);
            return new FetchDiagnostics(attempt, status, finalUrl, contentType, contentLength, bytesRead, hex, summary);
        }
        catch (FetchException)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            throw new FetchException(
                $"network error: {Sanitize($"{ex.GetType().Name}: {ex.Message}")}; final_url={RedactUrl(url)}; size={bytesRead}",
                retryable: true,
                inner: ex);
        }
    }

    internal static void ValidateResponseMetadata(FetchDiagnostics diag, long? expectedBytes)
    {
        if (diag.ContentLength.HasValue && diag.Size != diag.ContentLength.Value)
            throw new FetchException(
                $"Content-Length mismatch: declared {diag.ContentLength.Value}, received {diag.Size}; {diag.Format()}",
                retryable: true);

        if (expectedBytes.HasValue && diag.Size != expectedBytes.Value)
            throw new FetchException(
                $"unexpected size: expected {expectedBytes.Value}, got {diag.Size}; {diag.Format()}",
                retryable: true);
    }

    internal static void ValidateMp3File(string path, FetchDiagnostics diag)
    {
        try
        {
            using var fs = File.OpenRead(path);
            using var mpeg = new MpegFile(fs);
            if (mpeg.Channels <= 0 || mpeg.SampleRate <= 0 || mpeg.Length <= 0)
                throw new FetchException(
                    $"downloaded resource has unexpected MP3 format: channels={mpeg.Channels}, sample_rate={mpeg.SampleRate}; {diag.Format()}",
                    retryable: true);
        }
        catch (FetchException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new FetchException(
                $"downloaded resource is not a valid MP3: {Sanitize($"{ex.GetType().Name}: {ex.Message}")}; {diag.Format()}",
                retryable: true,
                inner: ex);
        }
    }

    internal static void ValidateItchArchive(string path, FetchDiagnostics diag, AudioSourceSpec source)
    {
        ValidateResponseMetadata(diag, source.ArchiveBytes);
        var member = source.ArchiveMember ?? throw new InvalidDataException("Missing archiveMember in manifest.");

        var maxMemberBytes = source.ArchiveMemberBytes ?? 128L * 1024 * 1024;
        byte[] memberBytes;
        try
        {
            using var archive = ZipFile.OpenRead(path);
            var entry = archive.GetEntry(member)
                ?? throw new InvalidDataException($"Archive does not contain '{member}'.");
            memberBytes = ReadZipEntryBounded(entry, maxMemberBytes, member);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            throw new FetchException(
                $"downloaded resource is not a valid ZIP archive with member '{member}': {Sanitize($"{ex.GetType().Name}: {ex.Message}")}; {diag.Format()}",
                retryable: true,
                inner: ex);
        }

        if (source.ArchiveMemberBytes.HasValue && memberBytes.Length != source.ArchiveMemberBytes.Value)
            throw new FetchException(
                $"unexpected archive member size: expected {source.ArchiveMemberBytes.Value}, got {memberBytes.Length}; member={member}; {diag.Format()}",
                retryable: true);

        if (memberBytes.Length < 4 || !memberBytes.AsSpan(0, 4).SequenceEqual("OggS"u8))
            throw new FetchException(
                $"downloaded archive member is not an OGG stream; member={member}; {diag.Format()}",
                retryable: true);

        try
        {
            using var reader = new VorbisReader(new MemoryStream(memberBytes), closeOnDispose: true);
            if (reader.Channels <= 0 || reader.SampleRate <= 0 || reader.TotalSamples <= 0)
                throw new FetchException(
                    $"downloaded archive member has unexpected OGG format: channels={reader.Channels}, sample_rate={reader.SampleRate}; member={member}",
                    retryable: true);
        }
        catch (FetchException)
        {
            throw;
        }
        catch (Exception ex)
        {
            throw new FetchException(
                $"downloaded archive member is not a valid OGG resource: {Sanitize($"{ex.GetType().Name}: {ex.Message}")}; member={member}",
                retryable: true,
                inner: ex);
        }

        var memberSha = ComputeSha256(memberBytes);
        if (!string.Equals(memberSha, source.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new FetchException(
                $"SHA-256 mismatch for archive member '{member}': expected {source.Sha256}, got {memberSha}",
                retryable: true);
    }

    internal static (bool Ok, string Details) CheckCachedHttpSource(string path, AudioSourceSpec source)
    {
        var size = new FileInfo(path).Length;
        var sha = ComputeSha256File(path);
        if (!string.Equals(sha, source.Sha256, StringComparison.OrdinalIgnoreCase))
            return (false, $"size={size}, sha256={sha}");
        if (source.Bytes.HasValue && size != source.Bytes.Value)
            return (false, $"size={size}, expected_size={source.Bytes.Value}");
        return (true, string.Empty);
    }

    internal static (bool Ok, string Details) CheckCachedItchSource(string path, AudioSourceSpec source)
    {
        var size = new FileInfo(path).Length;
        if (source.ArchiveBytes.HasValue && size != source.ArchiveBytes.Value)
            return (false, $"size={size}, expected_size={source.ArchiveBytes.Value}");

        var member = source.ArchiveMember;
        if (string.IsNullOrEmpty(member))
            return (false, "missing archiveMember");

        try
        {
            using var archive = ZipFile.OpenRead(path);
            var entry = archive.GetEntry(member);
            if (entry is null)
                return (false, $"missing member '{member}'");

            var maxMemberBytes = source.ArchiveMemberBytes ?? 128L * 1024 * 1024;
            var bytes = ReadZipEntryBounded(entry, maxMemberBytes, member);
            if (source.ArchiveMemberBytes.HasValue && bytes.Length != source.ArchiveMemberBytes.Value)
                return (false, $"member_size={bytes.Length}, expected_size={source.ArchiveMemberBytes.Value}");

            var sha = ComputeSha256(bytes);
            if (!string.Equals(sha, source.Sha256, StringComparison.OrdinalIgnoreCase))
                return (false, $"member_size={bytes.Length}, member_sha256={sha}");

            return (true, string.Empty);
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException)
        {
            return (false, Sanitize($"{ex.GetType().Name}: {ex.Message}"));
        }
    }

    internal static string ExtractItchUrl(JsonElement response, string stage, int attempt)
    {
        if (response.ValueKind != JsonValueKind.Object)
            throw new FetchException($"itch.io {stage} response is not a JSON object (attempt {attempt})", retryable: true);

        if (!response.TryGetProperty("url", out var urlProp))
            throw new FetchException($"itch.io {stage} response is missing 'url' (attempt {attempt})", retryable: true);

        if (urlProp.ValueKind != JsonValueKind.String)
            throw new FetchException($"itch.io {stage} response has empty or non-string 'url' (attempt {attempt})", retryable: true);

        var url = urlProp.GetString()?.Trim() ?? string.Empty;
        if (url.Length == 0 || url.Any(c => char.IsWhiteSpace(c) || c < 0x20 || c == 0x7F))
            throw new FetchException($"itch.io {stage} response has invalid 'url' (attempt {attempt})", retryable: true);

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !IsAllowedItchHost(uri.Host))
        {
            throw new FetchException($"itch.io {stage} response has invalid or untrusted 'url' (attempt {attempt})", retryable: true);
        }

        return url;
    }

    internal static bool IsAllowedItchHost(string hostname)
    {
        var host = hostname.TrimEnd('.').ToLowerInvariant();
        if (host == "itch.io" || host.EndsWith(".itch.io", StringComparison.Ordinal))
            return true;
        if (host == "itch.zone" || host.EndsWith(".itch.zone", StringComparison.Ordinal))
            return true;
        return ItchMirrorHostRegex().IsMatch(host);
    }

    private static string? ExtractUploadId(string html, string fileName)
    {
        foreach (Match block in UploadBlockRegex().Matches(html))
        {
            if (!block.Value.Contains(fileName, StringComparison.OrdinalIgnoreCase))
                continue;
            var idMatch = DataUploadIdRegex().Match(block.Value);
            if (idMatch.Success)
                return idMatch.Groups[1].Value;
        }

        var fallback = Regex.Match(
            html,
            @"data-upload_id=""(\d+)""[^>]*>.*?" + Regex.Escape(fileName),
            RegexOptions.Singleline | RegexOptions.IgnoreCase,
            TimeSpan.FromSeconds(2));
        return fallback.Success ? fallback.Groups[1].Value : null;
    }

    private static byte[] ReadZipEntryBounded(ZipArchiveEntry entry, long maxBytes, string member)
    {
        if (entry.Length > maxBytes)
            throw new InvalidDataException($"Archive member '{member}' exceeds size limit ({entry.Length} > {maxBytes}).");

        using var stream = entry.Open();
        using var ms = new MemoryStream();
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = stream.Read(buffer, 0, buffer.Length)) > 0)
        {
            total += read;
            if (total > maxBytes)
                throw new InvalidDataException($"Archive member '{member}' exceeded size limit ({maxBytes} bytes).");
            ms.Write(buffer, 0, read);
        }

        return ms.ToArray();
    }

    private async Task RunWithRetriesAsync(
        string operation,
        Func<int, CancellationToken, Task> action,
        CancellationToken cancellationToken)
    {
        FetchException? lastFailure = null;
        var attemptsMade = 0;
        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            attemptsMade = attempt;
            try
            {
                // ResponseHeadersRead останавливает таймер HttpClient до чтения тела ответа.
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                deadline.CancelAfter(_http.Timeout);
                try
                {
                    await action(attempt, deadline.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new FetchException($"Request timed out after {_http.Timeout}.", retryable: true);
                }
                if (attempt > 1)
                    _log.WriteLine($"Attempt {attempt}/{MaxAttempts} succeeded for {operation}.");
                return;
            }
            catch (FetchException ex)
            {
                lastFailure = ex;
                _log.WriteLine($"Attempt {attempt}/{MaxAttempts} failed for {operation}: {ex.Message}");
                if (!ex.Retryable || attempt >= MaxAttempts)
                    break;

                var wait = TimeSpan.FromSeconds(Math.Pow(2, attempt - 1));
                _log.WriteLine($"Retrying {operation} in {wait.TotalSeconds:0.0}s ...");
                await _delay(wait, cancellationToken);
            }
        }

        throw new InvalidOperationException(
            $"Failed to fetch {operation} after {attemptsMade} attempt(s): {lastFailure?.Message}",
            lastFailure);
    }

    internal static string RedactUrl(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return Sanitize(url);

        var query = uri.Query;
        if (!string.IsNullOrEmpty(query))
        {
            var trimmed = query.TrimStart('?');
            var pairs = trimmed.Split('&', StringSplitOptions.RemoveEmptyEntries);
            var redact = pairs.Any(pair =>
            {
                var eq = pair.IndexOf('=');
                var name = (eq >= 0 ? pair[..eq] : pair).ToLowerInvariant();
                var value = eq >= 0 ? pair[(eq + 1)..] : string.Empty;
                return name.StartsWith("x-amz-", StringComparison.Ordinal)
                    || name.Contains("token", StringComparison.Ordinal)
                    || name.Contains("secret", StringComparison.Ordinal)
                    || name.Contains("signature", StringComparison.Ordinal)
                    || name.Contains("credential", StringComparison.Ordinal)
                    || name.Contains("password", StringComparison.Ordinal)
                    || name.Contains("session", StringComparison.Ordinal)
                    || name.Contains("auth", StringComparison.Ordinal)
                    || name.Contains("key", StringComparison.Ordinal)
                    || value.Length > 80;
            });
            query = redact ? "?<redacted>" : query;
        }

        var builder = new UriBuilder(uri)
        {
            UserName = string.Empty,
            Password = string.Empty,
            Query = query.TrimStart('?'),
            Fragment = string.Empty
        };
        return builder.Uri.ToString();
    }

    private static string? SummarizeHtmlFile(string path, int limit = 180)
    {
        byte[] data;
        try
        {
            using var fs = File.OpenRead(path);
            var toRead = (int)Math.Min(64 * 1024, fs.Length);
            if (toRead == 0)
                return null;
            data = new byte[toRead];
            var read = fs.Read(data, 0, toRead);
            if (read == 0)
                return null;
            if (read < data.Length)
                Array.Resize(ref data, read);
        }
        catch (IOException)
        {
            return null;
        }

        var head = Encoding.UTF8.GetString(data, 0, Math.Min(1024, data.Length)).TrimStart().ToLowerInvariant();
        if (!head.Contains("<html", StringComparison.Ordinal) && !head.StartsWith("<!doctype html", StringComparison.Ordinal))
            return null;

        var text = Encoding.UTF8.GetString(data);
        var titleMatch = HtmlTitleRegex().Match(text);
        var title = titleMatch.Success ? Sanitize(HtmlTagRegex().Replace(titleMatch.Groups[1].Value, " ")) : string.Empty;
        var body = HtmlTagRegex().Replace(HtmlScriptStyleRegex().Replace(text, " "), " ");
        body = Sanitize(body);
        var summary = string.IsNullOrEmpty(title) ? $"text={body}" : $"title={title}; text={body}";
        return Sanitize(summary, limit);
    }

    private static bool IsRetryableStatus(int status) => status is 408 or 425 or 429 || status is >= 500 and <= 599;

    internal static string ComputeSha256File(string path)
    {
        using var fs = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(fs)).ToLowerInvariant();
    }

    internal static string ComputeSha256(byte[] data) =>
        Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    private static string NewTempPath(string destination)
    {
        var dir = Path.GetDirectoryName(destination) ?? ".";
        Directory.CreateDirectory(dir);
        return Path.Combine(dir, $"{Path.GetFileName(destination)}.{Guid.NewGuid():N}.tmp");
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
                File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    private static string Sanitize(string value, int limit = 240)
    {
        var clean = ControlCharsRegex().Replace(value, " ").Trim();
        return clean.Length > limit ? clean[..(limit - 3)] + "..." : clean;
    }

    public void Dispose()
    {
        if (_ownsHttp)
            _http.Dispose();
    }

    [GeneratedRegex(@"[\x00-\x1f\x7f]+")]
    private static partial Regex ControlCharsRegex();

    [GeneratedRegex(@"^itchio-mirror\.[a-z0-9]+\.r2\.cloudflarestorage\.com$")]
    private static partial Regex ItchMirrorHostRegex();

    [GeneratedRegex(@"name=""csrf_token""[^>]*value=""([^""]+)""")]
    private static partial Regex CsrfTokenRegex();

    [GeneratedRegex(@"value=""([^""]+)""[^>]*name=""csrf_token""")]
    private static partial Regex CsrfTokenAltRegex();

    [GeneratedRegex(@"<div class=""upload"">.*?</div>\s*</div>", RegexOptions.Singleline)]
    private static partial Regex UploadBlockRegex();

    [GeneratedRegex(@"data-upload_id=""(\d+)""")]
    private static partial Regex DataUploadIdRegex();

    [GeneratedRegex(@"<title[^>]*>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex HtmlTitleRegex();

    [GeneratedRegex(@"<script\b[^>]*>.*?</script>|<style\b[^>]*>.*?</style>|<noscript\b[^>]*>.*?</noscript>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex HtmlScriptStyleRegex();

    [GeneratedRegex(@"<[^>]+>")]
    private static partial Regex HtmlTagRegex();
}

internal sealed record FetchDiagnostics(
    int Attempt,
    int? Status,
    string FinalUrl,
    string? ContentType,
    long? ContentLength,
    long Size,
    string Sha256,
    string? ContentSummary = null)
{
    public string Format()
    {
        var parts = new List<string>();
        if (Status.HasValue) parts.Add($"status={Status.Value}");
        if (!string.IsNullOrEmpty(FinalUrl)) parts.Add($"final_url={AudioFetcher.RedactUrl(FinalUrl)}");
        if (ContentType is not null) parts.Add($"content_type={(ContentType.Length == 0 ? "<empty>" : ContentType)}");
        if (ContentLength.HasValue) parts.Add($"content_length={ContentLength.Value}");
        parts.Add($"size={Size}");
        parts.Add($"sha256={Sha256}");
        if (!string.IsNullOrEmpty(ContentSummary))
        {
            parts.Add("Received HTML instead of the requested file. The site may be blocking automated downloads (anti-bot protection).");
            parts.Add($"summary={ContentSummary}");
        }
        return string.Join(", ", parts);
    }
}

internal sealed class FetchException(string message, bool retryable, Exception? inner = null)
    : Exception(message, inner)
{
    public bool Retryable { get; } = retryable;
}
