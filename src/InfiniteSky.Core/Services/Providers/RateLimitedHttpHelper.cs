using System.Net;
using System.Net.Http.Headers;
using InfiniteSky.Core.Interfaces;

namespace InfiniteSky.Core.Services.Providers;

/// <summary>
/// Shared HTTP helper enforcing API etiquette:
/// - Descriptive User-Agent: InfiniteSky/1.0.0 (&lt;contact-email&gt;)
/// - 1 request/second rate limiting for MusicBrainz via SemaphoreSlim
/// - Exponential backoff on HTTP 429 and 503 responses
/// </summary>
public sealed class RateLimitedHttpHelper : IDisposable
{
    private const string AppNameVersion = "InfiniteSky/1.0.0";
    private const string DefaultContactEmail = "contact@infinitesky.app";
    private const int MaxRetries = 3;
    private static readonly TimeSpan MusicBrainzMinInterval = TimeSpan.FromMilliseconds(1050);

    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private readonly ISettingsService? _settingsService;
    private readonly SemaphoreSlim _musicBrainzGate = new(1, 1);

    private DateTime _lastMusicBrainzRequestUtc = DateTime.MinValue;
    private string? _cachedContactEmail;
    private DateTime _emailLoadedUtc = DateTime.MinValue;

    public RateLimitedHttpHelper(ISettingsService? settingsService = null, HttpClient? httpClient = null)
    {
        _settingsService = settingsService;
        if (httpClient != null)
        {
            _httpClient = httpClient;
            _ownsHttpClient = false;
        }
        else
        {
            _httpClient = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(20)
            };
            _ownsHttpClient = true;
        }
    }

    public void UpdateContactEmail(string? email)
    {
        _cachedContactEmail = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
        _emailLoadedUtc = DateTime.UtcNow;
    }

    public async Task<string> GetUserAgentAsync(CancellationToken ct = default)
    {
        if (_settingsService != null && (DateTime.UtcNow - _emailLoadedUtc) > TimeSpan.FromMinutes(2))
        {
            try
            {
                var settings = await _settingsService.LoadAsync(ct).ConfigureAwait(false);
                _cachedContactEmail = string.IsNullOrWhiteSpace(settings.MusicBrainzContactEmail)
                    ? null
                    : settings.MusicBrainzContactEmail.Trim();
                _emailLoadedUtc = DateTime.UtcNow;
            }
            catch
            {
                // Keep fallback if settings are temporarily unavailable.
            }
        }

        var contact = string.IsNullOrWhiteSpace(_cachedContactEmail)
            ? DefaultContactEmail
            : _cachedContactEmail;

        return $"{AppNameVersion} ({contact})";
    }

    public async Task<HttpResponseMessage> SendAsync(
        Func<HttpRequestMessage> requestFactory,
        bool rateLimitMusicBrainz = false,
        CancellationToken ct = default)
    {
        var userAgent = await GetUserAgentAsync(ct).ConfigureAwait(false);

        for (int attempt = 0; attempt <= MaxRetries; attempt++)
        {
            ct.ThrowIfCancellationRequested();

            if (rateLimitMusicBrainz)
            {
                await WaitForMusicBrainzSlotAsync(ct).ConfigureAwait(false);
            }

            using var request = requestFactory();
            if (!request.Headers.Contains("User-Agent"))
            {
                request.Headers.TryAddWithoutValidation("User-Agent", userAgent);
            }

            HttpResponseMessage response;
            try
            {
                response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false);
            }
            catch (HttpRequestException) when (attempt < MaxRetries)
            {
                await DelayBackoffAsync(attempt, retryAfter: null, ct).ConfigureAwait(false);
                continue;
            }
            catch (TaskCanceledException) when (!ct.IsCancellationRequested && attempt < MaxRetries)
            {
                await DelayBackoffAsync(attempt, retryAfter: null, ct).ConfigureAwait(false);
                continue;
            }

            if ((response.StatusCode == HttpStatusCode.TooManyRequests ||
                 response.StatusCode == HttpStatusCode.ServiceUnavailable) &&
                attempt < MaxRetries)
            {
                var retryAfter = response.Headers.RetryAfter;
                response.Dispose();
                await DelayBackoffAsync(attempt, retryAfter, ct).ConfigureAwait(false);
                continue;
            }

            return response;
        }

        throw new HttpRequestException("Request failed after maximum retry attempts.");
    }

    public async Task<(bool Success, HttpStatusCode StatusCode, string Body)> GetStringAsync(
        string url,
        bool rateLimitMusicBrainz = false,
        Action<HttpRequestMessage>? configureRequest = null,
        CancellationToken ct = default)
    {
        using var response = await SendAsync(() =>
        {
            var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            configureRequest?.Invoke(req);
            return req;
        }, rateLimitMusicBrainz, ct).ConfigureAwait(false);

        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return (response.IsSuccessStatusCode, response.StatusCode, body);
    }

    public async Task<(bool Success, HttpStatusCode StatusCode, string Body)> PostFormAsync(
        string url,
        IEnumerable<KeyValuePair<string, string>> formFields,
        bool rateLimitMusicBrainz = false,
        CancellationToken ct = default)
    {
        var fieldsList = formFields.ToList();
        using var response = await SendAsync(() =>
        {
            var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new FormUrlEncodedContent(fieldsList)
            };
            req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            return req;
        }, rateLimitMusicBrainz, ct).ConfigureAwait(false);

        var body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return (response.IsSuccessStatusCode, response.StatusCode, body);
    }

    public async Task<(long? ContentLength, string? ContentType)> ProbeHeadAsync(
        string url,
        CancellationToken ct = default)
    {
        try
        {
            using var response = await SendAsync(
                () => new HttpRequestMessage(HttpMethod.Head, url),
                rateLimitMusicBrainz: false,
                ct: ct).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return (null, null);
            }

            var length = response.Content.Headers.ContentLength;
            var mediaType = response.Content.Headers.ContentType?.MediaType;
            return (length, mediaType);
        }
        catch
        {
            return (null, null);
        }
    }

    public async Task<byte[]?> DownloadBytesAsync(string url, CancellationToken ct = default)
    {
        try
        {
            using var response = await SendAsync(
                () => new HttpRequestMessage(HttpMethod.Get, url),
                rateLimitMusicBrainz: false,
                ct: ct).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            return await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(false);
        }
        catch
        {
            return null;
        }
    }

    private async Task WaitForMusicBrainzSlotAsync(CancellationToken ct)
    {
        await _musicBrainzGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var elapsed = DateTime.UtcNow - _lastMusicBrainzRequestUtc;
            if (elapsed < MusicBrainzMinInterval)
            {
                var waitTime = MusicBrainzMinInterval - elapsed;
                await Task.Delay(waitTime, ct).ConfigureAwait(false);
            }

            _lastMusicBrainzRequestUtc = DateTime.UtcNow;
        }
        finally
        {
            _musicBrainzGate.Release();
        }
    }

    private static async Task DelayBackoffAsync(int attempt, RetryConditionHeaderValue? retryAfter, CancellationToken ct)
    {
        TimeSpan delay;
        if (retryAfter?.Delta is TimeSpan delta && delta > TimeSpan.Zero && delta <= TimeSpan.FromSeconds(30))
        {
            delay = delta;
        }
        else if (retryAfter?.Date is DateTimeOffset date)
        {
            var computed = date - DateTimeOffset.UtcNow;
            delay = computed > TimeSpan.Zero && computed <= TimeSpan.FromSeconds(30)
                ? computed
                : TimeSpan.FromSeconds(Math.Pow(2, attempt));
        }
        else
        {
            var jitterMs = Random.Shared.Next(100, 450);
            delay = TimeSpan.FromSeconds(Math.Pow(2, attempt)) + TimeSpan.FromMilliseconds(jitterMs);
        }

        await Task.Delay(delay, ct).ConfigureAwait(false);
    }

    public void Dispose()
    {
        _musicBrainzGate.Dispose();
        if (_ownsHttpClient)
        {
            _httpClient.Dispose();
        }
    }
}
