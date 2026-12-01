using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using CaterpillarMHE.Application.Algorithms;
using CaterpillarMHE.Application.DTOs;
using CaterpillarMHE.Application.Interfaces;
using CaterpillarMHE.Infrastructure.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace CaterpillarMHE.Infrastructure.External;

/// <summary>
/// Secure server-side HTTP client for SkyNav GPS API v2.
/// Enforces HTTPS + *.skynavgps.com domain allowlisting, disables automatic redirects
/// so Authorization headers cannot leak, caps response body size, and never logs secrets.
/// </summary>
public sealed class SkyNavGpsClient : ISkyNavGpsClient
{
    private const int MaxResponseBytes = 5 * 1024 * 1024;

    private readonly HttpClient _httpClient;
    private readonly IOptionsMonitor<SkyNavSettings> _settingsMonitor;
    private readonly ILogger<SkyNavGpsClient> _logger;

    public SkyNavGpsClient(
        HttpClient httpClient,
        IOptionsMonitor<SkyNavSettings> settingsMonitor,
        ILogger<SkyNavGpsClient> logger)
    {
        _httpClient = httpClient;
        _settingsMonitor = settingsMonitor;
        _logger = logger;
    }

    public SkyNavClientConfigSummary GetConfigSummary()
    {
        var settings = _settingsMonitor.CurrentValue;
        var validation = SkyNavUrlValidator.Validate(settings);
        int pollSeconds = Math.Clamp(settings.PollIntervalSeconds, 1, 300);

        return new SkyNavClientConfigSummary(
            validation.IsValid,
            validation.SafeHost,
            pollSeconds,
            validation.ErrorMessage);
    }

    public SkyNavFetchResult ParseExternalPayload(string rawJson)
    {
        var mapperOptions = BuildMapperOptions(_settingsMonitor.CurrentValue);
        return SkyNavPayloadMapper.ParsePayload(rawJson, mapperOptions);
    }

    public async Task<SkyNavFetchResult> FetchLiveObservationsAsync(CancellationToken ct = default)
    {
        var settings = _settingsMonitor.CurrentValue;
        var validation = SkyNavUrlValidator.Validate(settings);
        if (!validation.IsValid || validation.ValidatedUri is null)
        {
            return new SkyNavFetchResult([], 0, validation.ErrorMessage ?? "SkyNav configuration invalid.");
        }

        int timeoutSeconds = Math.Clamp(settings.TimeoutSeconds, 2, 60);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        using var request = BuildRequestMessage(validation.ValidatedUri, settings);

        HttpResponseMessage response;
        try
        {
            response = await _httpClient.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new SkyNavFetchResult([], 0, $"SkyNav API request timed out after {timeoutSeconds}s.");
        }
        catch (HttpRequestException)
        {
            _logger.LogWarning("Network failure reaching SkyNav host {Host}", validation.SafeHost);
            return new SkyNavFetchResult([], 0, $"Unable to connect to SkyNav host ({validation.SafeHost}).");
        }

        using (response)
        {
            int statusCode = (int)response.StatusCode;
            if (statusCode is >= 300 and < 400)
            {
                return new SkyNavFetchResult([], 0, "SkyNav API attempted an HTTP redirect, blocked for credential safety.", statusCode);
            }

            if (statusCode is 401 or 403)
            {
                return new SkyNavFetchResult([], 0, $"SkyNav API rejected authorization (HTTP {statusCode}). Check SKYNAV_AUTHORIZATION_KEY in .env.", statusCode);
            }

            if (!response.IsSuccessStatusCode)
            {
                return new SkyNavFetchResult([], 0, $"SkyNav API returned HTTP {statusCode}.", statusCode);
            }

            string rawJson = await ReadBoundedBodyAsync(response, timeoutCts.Token);
            var mapperOptions = BuildMapperOptions(settings);
            var parsed = SkyNavPayloadMapper.ParsePayload(rawJson, mapperOptions);
            return parsed with { HttpStatusCode = statusCode };
        }
    }

    private static HttpRequestMessage BuildRequestMessage(Uri targetUri, SkyNavSettings settings)
    {
        var method = settings.HttpMethod.Trim().Equals("POST", StringComparison.OrdinalIgnoreCase)
            ? HttpMethod.Post
            : HttpMethod.Get;

        var request = new HttpRequestMessage(method, targetUri);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.ParseAdd("CaterpillarMHE-Tracker/2.0");

        string headerName = string.IsNullOrWhiteSpace(settings.AuthHeader)
            ? "Authorization"
            : settings.AuthHeader.Trim();

        string authValue = FormatAuthorizationValue(settings.AuthorizationKey, settings.AuthScheme);
        request.Headers.TryAddWithoutValidation(headerName, authValue);

        if (!string.IsNullOrWhiteSpace(settings.ExtraHeadersJson))
        {
            ApplyExtraHeaders(request, settings.ExtraHeadersJson);
        }

        if (method == HttpMethod.Post)
        {
            string body = string.IsNullOrWhiteSpace(settings.RequestBody) ? "{}" : settings.RequestBody;
            request.Content = new StringContent(body, Encoding.UTF8, "application/json");
        }

        return request;
    }

    public static string FormatAuthorizationValue(string rawKey, string? scheme)
    {
        string trimmedKey = rawKey.Trim();
        if (trimmedKey.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ||
            trimmedKey.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase) ||
            trimmedKey.StartsWith("Token ", StringComparison.OrdinalIgnoreCase))
        {
            return trimmedKey;
        }

        string cleanScheme = (scheme ?? string.Empty).Trim();
        return string.IsNullOrEmpty(cleanScheme)
            ? trimmedKey
            : $"{cleanScheme} {trimmedKey}";
    }

    private static void ApplyExtraHeaders(HttpRequestMessage request, string extraHeadersJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(extraHeadersJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return;

            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                if (prop.Name.Equals("Authorization", StringComparison.OrdinalIgnoreCase) ||
                    prop.Name.Equals("Host", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string? val = prop.Value.ValueKind == JsonValueKind.String
                    ? prop.Value.GetString()
                    : prop.Value.GetRawText();

                if (!string.IsNullOrWhiteSpace(val))
                {
                    request.Headers.TryAddWithoutValidation(prop.Name, val);
                }
            }
        }
        catch (JsonException)
        {
            // Ignore malformed optional extra headers JSON rather than crashing polling
        }
    }

    private static async Task<string> ReadBoundedBodyAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.Content.Headers.ContentLength is > MaxResponseBytes)
        {
            throw new InvalidOperationException("SkyNav API response exceeded maximum allowed payload size.");
        }

        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var ms = new MemoryStream();
        byte[] buffer = new byte[16 * 1024];
        int totalRead = 0;
        int read;
        while ((read = await stream.ReadAsync(buffer, ct)) > 0)
        {
            totalRead += read;
            if (totalRead > MaxResponseBytes)
            {
                throw new InvalidOperationException("SkyNav API response exceeded maximum allowed payload size.");
            }
            ms.Write(buffer, 0, read);
        }

        return Encoding.UTF8.GetString(ms.ToArray());
    }

    private static SkyNavMapperOptions BuildMapperOptions(SkyNavSettings settings)
    {
        return new SkyNavMapperOptions
        {
            DefaultVehicleId = string.IsNullOrWhiteSpace(settings.DefaultVehicleId)
                ? "MH001"
                : settings.DefaultVehicleId.Trim(),
            SpeedUnit = string.IsNullOrWhiteSpace(settings.SpeedUnit) ? "kmh" : settings.SpeedUnit.Trim(),
            TimezoneOffset = string.IsNullOrWhiteSpace(settings.TimezoneOffset) ? "+05:30" : settings.TimezoneOffset.Trim(),
            VehicleMap = ParseVehicleMap(settings.VehicleMap),
            VehicleFilter = ParseVehicleFilter(settings.VehicleFilter)
        };
    }

    private static Dictionary<string, string>? ParseVehicleMap(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv)) return null;

        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string pair in csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int idx = pair.IndexOf('=');
            if (idx <= 0 || idx >= pair.Length - 1) continue;

            string source = pair[..idx].Trim();
            string target = pair[(idx + 1)..].Trim();
            if (!string.IsNullOrEmpty(source) && !string.IsNullOrEmpty(target))
            {
                map[source] = target;
            }
        }

        return map.Count > 0 ? map : null;
    }

    private static HashSet<string>? ParseVehicleFilter(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv)) return null;

        var set = new HashSet<string>(
            csv.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            StringComparer.OrdinalIgnoreCase);

        return set.Count > 0 ? set : null;
    }
}
