using System.Net;

namespace CaterpillarMHE.Infrastructure.Configuration;

public sealed class MongoDbSettings
{
    public const string SectionName = "MongoDbSettings";

    public string ConnectionString { get; set; } = "mongodb://127.0.0.1:27017/caterpillar-tracker";
    public string DatabaseName { get; set; } = "caterpillar-tracker";
    public int ServerSelectionTimeoutMs { get; set; } = 2000;
    public bool UseInMemoryFallbackWhenOffline { get; set; } = true;
}

public sealed class DataFilesSettings
{
    public const string SectionName = "DataFiles";

    public string RoadsJsonPath { get; set; } = "Data/roads.json";
    public string LandmarksJsonPath { get; set; } = "Data/facilityLandmarks.json";
}

public sealed class SkyNavSettings
{
    public const string SectionName = "SkyNav";

    public string ApiUrl { get; set; } = string.Empty;
    public string AuthorizationKey { get; set; } = string.Empty;
    public string AuthHeader { get; set; } = "Authorization";
    public string AuthScheme { get; set; } = string.Empty;
    public string ExtraHeadersJson { get; set; } = string.Empty;
    public string HttpMethod { get; set; } = "GET";
    public string RequestBody { get; set; } = string.Empty;
    public int PollIntervalSeconds { get; set; } = 3;
    public int TimeoutSeconds { get; set; } = 10;
    public bool AutoStart { get; set; } = true;
    public string SpeedUnit { get; set; } = "kmh";
    public string TimezoneOffset { get; set; } = "+05:30";
    public string DefaultVehicleId { get; set; } = "MH001";
    public string VehicleMap { get; set; } = string.Empty;
    public string VehicleFilter { get; set; } = string.Empty;
    public string AllowedHosts { get; set; } = ".skynavgps.com";
}

public sealed class ApiSecuritySettings
{
    public const string SectionName = "ApiSecurity";

    public string WebhookSecret { get; set; } = string.Empty;
    public string ControlApiKey { get; set; } = string.Empty;
    public int MaxWebhookBodyBytes { get; set; } = 1_048_576;
}

public readonly record struct SkyNavValidationResult(
    bool IsValid,
    Uri? ValidatedUri,
    string? SafeHost,
    string? ErrorMessage);

/// <summary>
/// Strictly validates SkyNav API configuration to prevent SSRF, plaintext credential transmission,
/// and non-SkyNav endpoint redirection.
/// </summary>
public static class SkyNavUrlValidator
{
    public static SkyNavValidationResult Validate(SkyNavSettings settings)
    {
        if (string.IsNullOrWhiteSpace(settings.ApiUrl) ||
            settings.ApiUrl.Contains("YOUR_", StringComparison.OrdinalIgnoreCase))
        {
            return new SkyNavValidationResult(
                false, null, null,
                "SkyNav API URL is not configured. Set SKYNAV_API_URL in .env.");
        }

        if (string.IsNullOrWhiteSpace(settings.AuthorizationKey) ||
            settings.AuthorizationKey.Contains("YOUR_", StringComparison.OrdinalIgnoreCase))
        {
            return new SkyNavValidationResult(
                false, null, null,
                "SkyNav Authorization Key is not configured. Set SKYNAV_AUTHORIZATION_KEY in .env.");
        }

        if (!Uri.TryCreate(settings.ApiUrl.Trim(), UriKind.Absolute, out var uri))
        {
            return new SkyNavValidationResult(
                false, null, null,
                "SKYNAV_API_URL must be a valid absolute HTTPS URL.");
        }

        if (!uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
        {
            return new SkyNavValidationResult(
                false, null, null,
                "SKYNAV_API_URL must use HTTPS to protect the Authorization Key.");
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            return new SkyNavValidationResult(
                false, null, null,
                "SKYNAV_API_URL must not contain embedded userinfo credentials.");
        }

        string host = uri.Host;
        if (string.IsNullOrWhiteSpace(host) ||
            host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
            IPAddress.TryParse(host, out _) ||
            !host.Contains('.', StringComparison.Ordinal))
        {
            return new SkyNavValidationResult(
                false, null, null,
                "SKYNAV_API_URL host must be a valid public domain under *.skynavgps.com.");
        }

        if (!IsHostAllowed(host, settings.AllowedHosts))
        {
            return new SkyNavValidationResult(
                false, null, null,
                "SKYNAV_API_URL host is not in the allowed *.skynavgps.com domain list.");
        }

        if (!uri.AbsolutePath.Contains("/api_v2", StringComparison.OrdinalIgnoreCase))
        {
            return new SkyNavValidationResult(
                false, null, null,
                "SKYNAV_API_URL path must target /api_v2/.");
        }

        string method = (settings.HttpMethod ?? "GET").Trim().ToUpperInvariant();
        if (method is not ("GET" or "POST"))
        {
            return new SkyNavValidationResult(
                false, null, null,
                "SKYNAV_HTTP_METHOD must be GET or POST.");
        }

        return new SkyNavValidationResult(true, uri, host, null);
    }

    private static bool IsHostAllowed(string host, string? allowedHostsCsv)
    {
        string configured = string.IsNullOrWhiteSpace(allowedHostsCsv)
            ? ".skynavgps.com"
            : allowedHostsCsv;

        var rules = configured.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string rawRule in rules)
        {
            string domain = rawRule.Trim().TrimStart('.');
            if (string.IsNullOrWhiteSpace(domain)) continue;

            if (host.Equals(domain, StringComparison.OrdinalIgnoreCase) ||
                host.EndsWith("." + domain, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
