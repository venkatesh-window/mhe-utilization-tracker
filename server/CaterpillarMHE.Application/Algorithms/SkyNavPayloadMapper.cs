using System.Globalization;
using System.Text.Json;
using CaterpillarMHE.Application.DTOs;

namespace CaterpillarMHE.Application.Algorithms;

public sealed record SkyNavMapperOptions
{
    public string DefaultVehicleId { get; init; } = "MH001";
    public string SpeedUnit { get; init; } = "kmh";
    public string TimezoneOffset { get; init; } = "+05:30";
    public IReadOnlyDictionary<string, string>? VehicleMap { get; init; }
    public IReadOnlySet<string>? VehicleFilter { get; init; }
}

/// <summary>
/// Parses SkyNav GPS API v2 JSON payloads (single objects, arrays, or wrapped response envelopes)
/// into normalized metric <see cref="ObservationRequestDto"/> records.
/// </summary>
public static class SkyNavPayloadMapper
{
    private static readonly string[] WrapperKeys =
    [
        "VehicleData", "vehicle_data", "dataList",
        "data", "result", "results", "records", "items",
        "vehicles", "devices", "units", "positions", "locations",
        "gps", "tracking", "liveData", "payload", "response"
    ];

    private static readonly string[] NestedLocationKeys =
    [
        "location", "position", "gps", "coords", "coordinates", "lastLocation", "lastPosition"
    ];

    private static readonly string[] LatitudeKeys =
    [
        "latitude", "lat", "y", "lat_deg", "gpsLat", "deviceLat", "latValue"
    ];

    private static readonly string[] LongitudeKeys =
    [
        "longitude", "lng", "lon", "long", "x", "lng_deg", "lon_deg", "gpsLng", "gpsLon", "deviceLng", "lngValue", "lonValue"
    ];

    private static readonly string[] VehicleIdKeys =
    [
        "vehicleId", "vehicle_id", "vehicleNo", "vehicle_no", "vehicleNumber", "vehicle_number",
        "vehicleName", "vehicle_name", "regNo", "registrationNumber", "plateNumber",
        "deviceId", "device_id", "unitId", "unit_id", "imei", "imeino", "imeiNo", "trackerId", "tracker_id",
        "assetId", "asset_id", "name", "id"
    ];

    private static readonly string[] SpeedKeys =
    [
        "speed", "speedKmh", "speed_kmh", "speedKph", "speed_kph",
        "speedMs", "speed_ms", "velocity", "vel"
    ];

    private static readonly string[] HeadingKeys =
    [
        "heading", "course", "angle", "bearing", "direction", "cog", "azimuth"
    ];

    private static readonly string[] AccuracyKeys =
    [
        "accuracy", "gpsAccuracy", "gps_hdop", "gpsHdop", "hdop", "pdop"
    ];

    private static readonly string[] TimestampKeys =
    [
        "GPSActualTime", "gpsActualTime", "gps_actual_time",
        "timestamp", "gpsTime", "gps_time", "deviceTime", "device_time",
        "fixTime", "fix_time", "serverTime", "server_time", "updatedAt", "updated_at",
        "lastUpdate", "last_update", "dateTime", "datetime", "time", "ts"
    ];

    private static readonly string[] NaiveTimestampFormats =
    [
        "dd-MM-yyyy HH:mm:ss",
        "dd-MM-yyyy H:mm:ss",
        "dd-MM-yyyy HH:mm:ss.fff",
        "dd/MM/yyyy HH:mm:ss",
        "dd/MM/yyyy H:mm:ss",
        "yyyy-MM-dd HH:mm:ss",
        "yyyy-MM-dd HH:mm:ss.fff",
        "yyyy-MM-dd'T'HH:mm:ss",
        "yyyy-MM-dd'T'HH:mm:ss.fff"
    ];

    public static SkyNavFetchResult ParsePayload(string? rawJson, SkyNavMapperOptions? options = null)
    {
        options ??= new SkyNavMapperOptions();
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return new SkyNavFetchResult([], 0, "Empty response received from SkyNav API.");
        }

        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;

            if (root.ValueKind == JsonValueKind.Object)
            {
                string? upstreamErr = ExtractUpstreamError(root);
                if (upstreamErr is not null)
                {
                    return new SkyNavFetchResult([], 0, upstreamErr);
                }
            }

            var items = ExtractCandidateObjects(root, depth: 0);
            if (items.Count == 0)
            {
                return new SkyNavFetchResult([], 0, null);
            }

            var observations = new List<ObservationRequestDto>(items.Count);
            int invalidCount = 0;

            foreach (var item in items)
            {
                var parsed = TryMapItem(item, options, out bool filteredOut);
                if (filteredOut)
                {
                    continue;
                }

                if (parsed is null)
                {
                    invalidCount++;
                    continue;
                }

                observations.Add(parsed);
            }

            return new SkyNavFetchResult(observations, invalidCount, null);
        }
        catch (JsonException)
        {
            return new SkyNavFetchResult([], 0, "SkyNav API returned malformed JSON.");
        }
    }

    private static string? ExtractUpstreamError(JsonElement root)
    {
        if (TryGetPropertyIgnoreCase(root, "error", out var errProp))
        {
            if (errProp.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(errProp.GetString()))
            {
                return SanitizeMessage(errProp.GetString()!);
            }
            if (errProp.ValueKind == JsonValueKind.Object &&
                TryGetPropertyIgnoreCase(errProp, "message", out var nestedMsg) &&
                nestedMsg.ValueKind == JsonValueKind.String)
            {
                return SanitizeMessage(nestedMsg.GetString() ?? "SkyNav upstream error");
            }
        }

        foreach (string flag in new[] { "status", "success", "ok" })
        {
            if (TryGetPropertyIgnoreCase(root, flag, out var flagProp) &&
                flagProp.ValueKind == JsonValueKind.False)
            {
                string msg = TryGetStringProperty(root, "message")
                    ?? TryGetStringProperty(root, "msg")
                    ?? "SkyNav API returned unsuccessful status.";
                return SanitizeMessage(msg);
            }
        }

        return null;
    }

    private static List<JsonElement> ExtractCandidateObjects(JsonElement element, int depth)
    {
        if (depth > 3) return [];

        if (element.ValueKind == JsonValueKind.Array)
        {
            var list = new List<JsonElement>();
            foreach (var entry in element.EnumerateArray())
            {
                if (entry.ValueKind == JsonValueKind.Object)
                {
                    list.Add(entry);
                }
            }
            return list;
        }

        if (element.ValueKind != JsonValueKind.Object)
        {
            return [];
        }

        // Direct coordinate object
        if (HasDirectCoordinates(element))
        {
            return [element];
        }

        // Unwrap common envelope keys
        foreach (string key in WrapperKeys)
        {
            if (!TryGetPropertyIgnoreCase(element, key, out var child)) continue;
            if (child.ValueKind == JsonValueKind.Array || child.ValueKind == JsonValueKind.Object)
            {
                var nested = ExtractCandidateObjects(child, depth + 1);
                if (nested.Count > 0)
                {
                    return nested;
                }
            }
        }

        return [];
    }

    private static bool HasDirectCoordinates(JsonElement obj)
    {
        if (TryReadDouble(obj, LatitudeKeys, out _) && TryReadDouble(obj, LongitudeKeys, out _))
        {
            return true;
        }

        foreach (string nestedKey in NestedLocationKeys)
        {
            if (TryGetPropertyIgnoreCase(obj, nestedKey, out var nested) &&
                nested.ValueKind == JsonValueKind.Object &&
                TryReadDouble(nested, LatitudeKeys, out _) &&
                TryReadDouble(nested, LongitudeKeys, out _))
            {
                return true;
            }
        }

        return false;
    }

    private static ObservationRequestDto? TryMapItem(
        JsonElement item,
        SkyNavMapperOptions options,
        out bool filteredOut)
    {
        filteredOut = false;

        JsonElement coordSource = item;
        double lat = 0;
        double lon = 0;
        if (!TryReadDouble(coordSource, LatitudeKeys, out lat) ||
            !TryReadDouble(coordSource, LongitudeKeys, out lon))
        {
            bool foundNested = false;
            foreach (string nestedKey in NestedLocationKeys)
            {
                if (TryGetPropertyIgnoreCase(item, nestedKey, out var nested) &&
                    nested.ValueKind == JsonValueKind.Object &&
                    TryReadDouble(nested, LatitudeKeys, out lat) &&
                    TryReadDouble(nested, LongitudeKeys, out lon))
                {
                    coordSource = nested;
                    foundNested = true;
                    break;
                }
            }

            if (!foundNested)
            {
                return null;
            }
        }

        if (!double.IsFinite(lat) || !double.IsFinite(lon) ||
            lat < -90.0 || lat > 90.0 || lon < -180.0 || lon > 180.0 ||
            (Math.Abs(lat) < 1e-6 && Math.Abs(lon) < 1e-6))
        {
            return null;
        }

        string? rawVehicleId = ExtractVehicleId(item);
        string? mappedVehicleId = null;

        if (!string.IsNullOrWhiteSpace(rawVehicleId) && options.VehicleMap is not null)
        {
            if (options.VehicleMap.TryGetValue(rawVehicleId, out string? mapped))
            {
                mappedVehicleId = mapped;
            }
        }

        string resolvedVehicleId = SanitizeVehicleId(
            mappedVehicleId
            ?? rawVehicleId
            ?? options.DefaultVehicleId);

        if (options.VehicleFilter is { Count: > 0 })
        {
            bool rawMatches = !string.IsNullOrWhiteSpace(rawVehicleId) && options.VehicleFilter.Contains(rawVehicleId);
            bool resolvedMatches = options.VehicleFilter.Contains(resolvedVehicleId);
            if (!rawMatches && !resolvedMatches)
            {
                filteredOut = true;
                return null;
            }
        }

        double speedMs = ExtractSpeedMetersPerSecond(item, coordSource, options.SpeedUnit);
        double heading = ExtractHeading(item, coordSource);
        double accuracy = ExtractAccuracy(item, coordSource);
        string timestamp = ExtractTimestampIso(item, coordSource, options.TimezoneOffset);

        return new ObservationRequestDto
        {
            VehicleId = resolvedVehicleId,
            Latitude = lat,
            Longitude = lon,
            Speed = speedMs,
            Heading = heading,
            Accuracy = accuracy,
            Timestamp = timestamp
        };
    }

    private static string? ExtractVehicleId(JsonElement item)
    {
        string? direct = TryGetIdentifierString(item, VehicleIdKeys);
        if (!string.IsNullOrWhiteSpace(direct)) return direct;

        foreach (string containerKey in new[] { "vehicle", "device", "unit", "asset" })
        {
            if (TryGetPropertyIgnoreCase(item, containerKey, out var container) &&
                container.ValueKind == JsonValueKind.Object)
            {
                string? nested = TryGetIdentifierString(container, VehicleIdKeys);
                if (!string.IsNullOrWhiteSpace(nested)) return nested;
            }
        }

        return null;
    }

    private static double ExtractSpeedMetersPerSecond(JsonElement item, JsonElement coordSource, string defaultUnit)
    {
        foreach (string key in SpeedKeys)
        {
            if (!TryReadDouble(item, [key], out double val) &&
                !TryReadDouble(coordSource, [key], out val))
            {
                continue;
            }

            if (!double.IsFinite(val) || val < 0) return 0.0;

            if (key.Contains("ms", StringComparison.OrdinalIgnoreCase))
                return Math.Round(val, 4);
            if (key.Contains("kmh", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("kph", StringComparison.OrdinalIgnoreCase))
                return Math.Round(val / 3.6, 4);

            return defaultUnit.ToLowerInvariant() switch
            {
                "ms" or "m/s" => Math.Round(val, 4),
                "knots" or "kn" => Math.Round(val * 0.514444, 4),
                _ => Math.Round(val / 3.6, 4)
            };
        }

        return 0.0;
    }

    private static double ExtractHeading(JsonElement item, JsonElement coordSource)
    {
        if (TryReadDouble(item, HeadingKeys, out double val) ||
            TryReadDouble(coordSource, HeadingKeys, out val))
        {
            if (double.IsFinite(val))
            {
                double normalized = val % 360.0;
                if (normalized < 0) normalized += 360.0;
                return Math.Round(normalized, 2);
            }
        }

        return 0.0;
    }

    private static double ExtractAccuracy(JsonElement item, JsonElement coordSource)
    {
        foreach (string key in AccuracyKeys)
        {
            if (!TryReadDouble(item, [key], out double val) &&
                !TryReadDouble(coordSource, [key], out val))
            {
                continue;
            }

            if (!double.IsFinite(val) || val <= 0) continue;

            if (key.Contains("hdop", StringComparison.OrdinalIgnoreCase) ||
                key.Contains("pdop", StringComparison.OrdinalIgnoreCase))
            {
                return Math.Clamp(val * 4.0, 2.0, 25.0);
            }

            return Math.Clamp(val, 1.0, 50.0);
        }

        if (TryReadDouble(item, ["satellite_count", "satellites", "sat_count"], out double sats) && sats >= 10)
        {
            return 3.5;
        }

        return 4.0;
    }

    private static string ExtractTimestampIso(JsonElement item, JsonElement coordSource, string timezoneOffset)
    {
        foreach (string key in TimestampKeys)
        {
            if (!TryGetPropertyIgnoreCase(item, key, out var prop) &&
                !TryGetPropertyIgnoreCase(coordSource, key, out prop))
            {
                continue;
            }

            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out long epoch))
            {
                var dto = epoch > 9_999_999_999L
                    ? DateTimeOffset.FromUnixTimeMilliseconds(epoch)
                    : DateTimeOffset.FromUnixTimeSeconds(epoch);
                return dto.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
            }

            if (prop.ValueKind == JsonValueKind.String)
            {
                string? rawTs = prop.GetString()?.Trim();
                if (string.IsNullOrEmpty(rawTs)) continue;

                if (long.TryParse(rawTs, NumberStyles.Integer, CultureInfo.InvariantCulture, out long numEpoch))
                {
                    var dto = numEpoch > 9_999_999_999L
                        ? DateTimeOffset.FromUnixTimeMilliseconds(numEpoch)
                        : DateTimeOffset.FromUnixTimeSeconds(numEpoch);
                    return dto.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
                }

                // Explicit offset or Z
                if ((rawTs.EndsWith('Z') || rawTs.Contains('+', StringComparison.Ordinal) ||
                     (rawTs.Length > 10 && (rawTs[10] == 'T' || rawTs[10] == ' ') && rawTs.LastIndexOf('-') > 10)) &&
                    DateTimeOffset.TryParse(rawTs, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal, out var parsedWithOffset))
                {
                    return parsedWithOffset.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
                }

                // Exact naive formats (including Indian DD-MM-YYYY HH:mm:ss used by SkyNav)
                if (DateTime.TryParseExact(rawTs, NaiveTimestampFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var exactNaiveDt) ||
                    DateTime.TryParse(rawTs, CultureInfo.InvariantCulture, DateTimeStyles.None, out exactNaiveDt))
                {
                    var offset = ParseOffset(timezoneOffset);
                    var dto = new DateTimeOffset(DateTime.SpecifyKind(exactNaiveDt, DateTimeKind.Unspecified), offset);
                    return dto.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);
                }
            }
        }

        return DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
    }

    private static TimeSpan ParseOffset(string? timezoneOffset)
    {
        if (string.IsNullOrWhiteSpace(timezoneOffset)) return TimeSpan.Zero;
        string trimmed = timezoneOffset.Trim();
        bool negative = trimmed.StartsWith('-');
        if (trimmed.StartsWith('+') || trimmed.StartsWith('-'))
        {
            trimmed = trimmed[1..];
        }

        if (TimeSpan.TryParseExact(trimmed, @"hh\:mm", CultureInfo.InvariantCulture, out var parsed) ||
            TimeSpan.TryParse(trimmed, CultureInfo.InvariantCulture, out parsed))
        {
            return negative ? -parsed : parsed;
        }

        return TimeSpan.FromMinutes(330);
    }

    private static bool TryReadDouble(JsonElement obj, string[] keys, out double value)
    {
        foreach (string key in keys)
        {
            if (!TryGetPropertyIgnoreCase(obj, key, out var prop)) continue;

            if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDouble(out value))
            {
                return true;
            }

            if (prop.ValueKind == JsonValueKind.String &&
                double.TryParse(prop.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            {
                return true;
            }
        }

        value = 0;
        return false;
    }

    private static string? TryGetIdentifierString(JsonElement obj, string[] keys)
    {
        foreach (string key in keys)
        {
            if (!TryGetPropertyIgnoreCase(obj, key, out var prop)) continue;
            if (prop.ValueKind == JsonValueKind.String)
            {
                string? s = prop.GetString()?.Trim();
                if (!string.IsNullOrWhiteSpace(s) && !IsPlaceholderIdentifier(s))
                {
                    return s;
                }
            }
            else if (prop.ValueKind == JsonValueKind.Number)
            {
                return prop.GetRawText();
            }
        }
        return null;
    }

    private static bool IsPlaceholderIdentifier(string value) =>
        value.Equals("NA", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("N/A", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("null", StringComparison.OrdinalIgnoreCase) ||
        value.Equals("none", StringComparison.OrdinalIgnoreCase) ||
        value == "-";

    private static string? TryGetStringProperty(JsonElement obj, string key)
    {
        if (TryGetPropertyIgnoreCase(obj, key, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            return prop.GetString();
        }
        return null;
    }

    private static bool TryGetPropertyIgnoreCase(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.ValueKind == JsonValueKind.Object)
        {
            if (obj.TryGetProperty(name, out value))
            {
                return true;
            }

            foreach (var prop in obj.EnumerateObject())
            {
                if (prop.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    value = prop.Value;
                    return true;
                }
            }
        }

        value = default;
        return false;
    }

    private static string SanitizeVehicleId(string raw)
    {
        string trimmed = string.IsNullOrWhiteSpace(raw) ? "MH001" : raw.Trim();
        return trimmed.Length > 64 ? trimmed[..64] : trimmed;
    }

    private static string SanitizeMessage(string raw)
    {
        string trimmed = raw.Trim();
        return trimmed.Length > 200 ? trimmed[..200] : trimmed;
    }
}
