using System.Net;
using System.Text;
using CaterpillarMHE.Api.Configuration;
using CaterpillarMHE.Application.Algorithms;
using CaterpillarMHE.Infrastructure.Configuration;
using CaterpillarMHE.Infrastructure.External;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Xunit;

namespace CaterpillarMHE.Tests;

public sealed class SkyNavClientAndMapperTests
{
    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

        public HttpRequestMessage? LastRequest { get; private set; }
        public string? LastAuthHeader { get; private set; }

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastRequest = request;
            LastAuthHeader = request.Headers.TryGetValues("Authorization", out var vals)
                ? string.Join(",", vals)
                : null;
            return Task.FromResult(_handler(request));
        }
    }

    private sealed class StaticOptionsMonitor<T>(T current) : IOptionsMonitor<T>
    {
        public T CurrentValue { get; } = current;
        public T Get(string? name) => CurrentValue;
        public IDisposable? OnChange(Action<T, string?> listener) => null;
    }

    [Fact]
    public void SkyNavPayloadMapper_ParsesNestedEnvelopeAndConvertsUnitsAndImeiMap()
    {
        string json = """
        {
          "status": true,
          "data": {
            "vehicles": [
              {
                "imei": "864201051234567",
                "location": { "lat": 13.09375, "lng": 79.90755 },
                "speed": 18.0,
                "angle": 270,
                "hdop": 1.2,
                "gpsTime": "2026-11-27 09:30:00"
              },
              {
                "imei": "999999999999999",
                "lat": 0,
                "lng": 0
              }
            ]
          }
        }
        """;

        var options = new SkyNavMapperOptions
        {
            DefaultVehicleId = "MH001",
            SpeedUnit = "kmh",
            TimezoneOffset = "+05:30",
            VehicleMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["864201051234567"] = "MH001"
            }
        };

        var result = SkyNavPayloadMapper.ParsePayload(json, options);

        Assert.Null(result.UpstreamError);
        Assert.Single(result.Observations);
        Assert.Equal(1, result.InvalidCount);

        var obs = result.Observations[0];
        Assert.Equal("MH001", obs.VehicleId);
        Assert.Equal(13.09375, obs.Latitude);
        Assert.Equal(79.90755, obs.Longitude);
        Assert.Equal(5.0, obs.Speed!.Value, 3); // 18 km/h == 5.0 m/s
        Assert.Equal(270.0, obs.Heading);
        Assert.Equal(4.8, obs.Accuracy!.Value, 2); // hdop 1.2 * 4 = 4.8m
        Assert.Equal("2026-11-27T04:00:00.0000000Z", obs.Timestamp);
    }

    [Fact]
    public void SkyNavPayloadMapper_ParsesRealSkyNavVehicleDataDdMmYyyyIstFormat()
    {
        string json = """
        {
          "status": true,
          "message": "Vehicle data fetched successfully",
          "type": "multiple",
          "requested_count": 2,
          "found_count": 2,
          "VehicleData": [
            {
              "Vehicle_Name": "869888060130539",
              "Vehicle_No": "869888060130539",
              "Imeino": "869888060130539",
              "Latitude": "13.0989039",
              "Longitude": "79.9069733",
              "Speed": "18",
              "Angle": "179",
              "course": "179",
              "gps_hdop": "NA",
              "satellite_count": 15,
              "GPSActualTime": "27-11-2026 09:53:26",
              "Datetime": "27-11-2026 09:53:27"
            }
          ]
        }
        """;

        var result = SkyNavPayloadMapper.ParsePayload(json, new SkyNavMapperOptions
        {
            SpeedUnit = "kmh",
            TimezoneOffset = "+05:30"
        });

        Assert.Null(result.UpstreamError);
        Assert.Equal(0, result.InvalidCount);
        Assert.Single(result.Observations);
        var obs = result.Observations[0];
        Assert.Equal("869888060130539", obs.VehicleId);
        Assert.Equal(13.0989039, obs.Latitude!.Value, 6);
        Assert.Equal(79.9069733, obs.Longitude!.Value, 6);
        Assert.Equal(5.0, obs.Speed!.Value, 3);
        Assert.Equal(179.0, obs.Heading);
        Assert.Equal(3.5, obs.Accuracy);
        Assert.Equal("2026-11-27T04:23:26.0000000Z", obs.Timestamp);
    }

    [Fact]
    public void SkyNavPayloadMapper_ExtractsUpstreamErrorMessageSafely()
    {
        string json = """{ "status": false, "message": "Invalid device query" }""";
        var result = SkyNavPayloadMapper.ParsePayload(json);

        Assert.Empty(result.Observations);
        Assert.Equal("Invalid device query", result.UpstreamError);
    }

    [Fact]
    public void SkyNavPayloadMapper_SkipsPlaceholderIdentifiersAndFallsBackToImei()
    {
        string json = """
        {
          "status": true,
          "VehicleData": [
            {
              "Vehicle_No": "NA",
              "Vehicle_Name": "null",
              "Imeino": "869888060130539",
              "Latitude": "13.09375",
              "Longitude": "79.90755",
              "Speed": "12",
              "GPSActualTime": "27-11-2026 09:53:26"
            }
          ]
        }
        """;

        var result = SkyNavPayloadMapper.ParsePayload(json);
        Assert.Null(result.UpstreamError);
        Assert.Single(result.Observations);
        Assert.Equal("869888060130539", result.Observations[0].VehicleId);
    }

    [Theory]
    [InlineData("http://gps.skynavgps.com/api_v2/vehicles", "secret", false)]
    [InlineData("https://evil.com/api_v2/vehicles", "secret", false)]
    [InlineData("https://skynavgps.com.evil.com/api_v2/vehicles", "secret", false)]
    [InlineData("https://127.0.0.1/api_v2/vehicles", "secret", false)]
    [InlineData("https://localhost/api_v2/vehicles", "secret", false)]
    [InlineData("https://gps.skynavgps.com/api_v1/vehicles", "secret", false)]
    [InlineData("https://user:pass@gps.skynavgps.com/api_v2/vehicles", "secret", false)]
    [InlineData("https://YOUR_SUBDOMAIN.skynavgps.com/api_v2/vehicles", "secret", false)]
    [InlineData("https://gps.skynavgps.com/api_v2/vehicles", "YOUR_SKYNAV_AUTHORIZATION_KEY", false)]
    [InlineData("https://gps.skynavgps.com/api_v2/vehicles", "live-secret-token", true)]
    [InlineData("https://skynavgps.com/api_v2/live", "live-secret-token", true)]
    public void SkyNavUrlValidator_EnforcesHttpsDomainAndApiV2Rules(string url, string key, bool expectedValid)
    {
        var settings = new SkyNavSettings
        {
            ApiUrl = url,
            AuthorizationKey = key,
            AllowedHosts = ".skynavgps.com"
        };

        var result = SkyNavUrlValidator.Validate(settings);
        Assert.Equal(expectedValid, result.IsValid);
    }

    [Fact]
    public async Task SkyNavGpsClient_SendsAuthWithoutDoublePrefixAndMasksSecretsOnFailure()
    {
        const string secretToken = "SUPER_SECRET_LIVE_TOKEN_98765";
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Unauthorized)
        {
            Content = new StringContent("""{"error":"denied"}""", Encoding.UTF8, "application/json")
        });

        var client = new SkyNavGpsClient(
            new HttpClient(handler),
            new StaticOptionsMonitor<SkyNavSettings>(new SkyNavSettings
            {
                ApiUrl = "https://fleet.skynavgps.com/api_v2/vehicles?secretParam=abc",
                AuthorizationKey = $"Bearer {secretToken}",
                AuthScheme = "Bearer"
            }),
            NullLogger<SkyNavGpsClient>.Instance);

        var result = await client.FetchLiveObservationsAsync();

        Assert.Equal($"Bearer {secretToken}", handler.LastAuthHeader);
        Assert.NotNull(result.UpstreamError);
        Assert.DoesNotContain(secretToken, result.UpstreamError);
        Assert.DoesNotContain("secretParam", result.UpstreamError);
        Assert.Contains("401", result.UpstreamError);
    }

    [Fact]
    public async Task SkyNavGpsClient_BlocksHttpRedirectsToProtectCredentials()
    {
        var handler = new StubHttpMessageHandler(_ => new HttpResponseMessage(HttpStatusCode.Found));
        var client = new SkyNavGpsClient(
            new HttpClient(handler),
            new StaticOptionsMonitor<SkyNavSettings>(new SkyNavSettings
            {
                ApiUrl = "https://fleet.skynavgps.com/api_v2/vehicles",
                AuthorizationKey = "token-123",
                AuthScheme = ""
            }),
            NullLogger<SkyNavGpsClient>.Instance);

        var result = await client.FetchLiveObservationsAsync();

        Assert.Equal("token-123", handler.LastAuthHeader);
        Assert.NotNull(result.UpstreamError);
        Assert.Contains("redirect", result.UpstreamError, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DotEnvLoader_ParsesQuotedValuesCommentsAndEmptyOverrides()
    {
        string tempFile = Path.Combine(Path.GetTempPath(), $"cat-mhe-dotenv-{Guid.NewGuid():N}.env");
        try
        {
            File.WriteAllText(tempFile, """
                # comment line
                export TEST_DOTENV_URL="https://app.skynavgps.com/api_v2/live" # inline comment
                TEST_DOTENV_KEY='my#secret$key'
                TEST_DOTENV_EMPTY=
                """);

            string? priorUrl = Environment.GetEnvironmentVariable("TEST_DOTENV_URL");
            string? priorKey = Environment.GetEnvironmentVariable("TEST_DOTENV_KEY");
            try
            {
                Environment.SetEnvironmentVariable("TEST_DOTENV_URL", null);
                Environment.SetEnvironmentVariable("TEST_DOTENV_KEY", null);

                var parsed = DotEnvLoader.LoadFile(tempFile);
                Assert.Equal("https://app.skynavgps.com/api_v2/live", parsed["TEST_DOTENV_URL"]);
                Assert.Equal("my#secret$key", parsed["TEST_DOTENV_KEY"]);
                Assert.Equal(string.Empty, parsed["TEST_DOTENV_EMPTY"]);
            }
            finally
            {
                Environment.SetEnvironmentVariable("TEST_DOTENV_URL", priorUrl);
                Environment.SetEnvironmentVariable("TEST_DOTENV_KEY", priorKey);
            }
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
        }
    }
}
