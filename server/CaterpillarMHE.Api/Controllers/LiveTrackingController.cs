using System.Text;
using CaterpillarMHE.Api.Filters;
using CaterpillarMHE.Application.DTOs;
using CaterpillarMHE.Application.Interfaces;
using CaterpillarMHE.Infrastructure.Configuration;
using CaterpillarMHE.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;

namespace CaterpillarMHE.Api.Controllers;

[ApiController]
[Route("api/live-tracking")]
public sealed class LiveTrackingController : ControllerBase
{
    private readonly ILiveTrackingService _liveTrackingService;
    private readonly IVehicleTrackingService _trackingService;
    private readonly MongoDbContext _mongoContext;
    private readonly IOptionsMonitor<ApiSecuritySettings> _securitySettings;

    public LiveTrackingController(
        ILiveTrackingService liveTrackingService,
        IVehicleTrackingService trackingService,
        MongoDbContext mongoContext,
        IOptionsMonitor<ApiSecuritySettings> securitySettings)
    {
        _liveTrackingService = liveTrackingService;
        _trackingService = trackingService;
        _mongoContext = mongoContext;
        _securitySettings = securitySettings;
    }

    [HttpGet("status")]
    public ActionResult<LiveTrackingStatusDto> GetStatus() =>
        Ok(_liveTrackingService.GetStatus());

    [ControlApiKey]
    [EnableRateLimiting("live-control")]
    [HttpPost("start")]
    public async Task<ActionResult<LiveTrackingStatusDto>> Start(
        [FromBody] LiveTrackingStartRequestDto? request,
        CancellationToken ct)
    {
        var status = await _liveTrackingService.StartAsync(request?.PollIntervalSeconds, ct);
        return Ok(status);
    }

    [ControlApiKey]
    [EnableRateLimiting("live-control")]
    [HttpPost("stop")]
    public ActionResult<LiveTrackingStatusDto> Stop() =>
        Ok(_liveTrackingService.Stop());

    [ControlApiKey]
    [EnableRateLimiting("live-sync")]
    [HttpPost("sync")]
    public async Task<ActionResult<LiveSyncResultDto>> SyncNow(CancellationToken ct)
    {
        var result = await _liveTrackingService.SyncOnceAsync(ct);
        return Ok(result);
    }

    [ControlApiKey]
    [EnableRateLimiting("live-control")]
    [HttpPost("reset")]
    public async Task<ActionResult<LiveTrackingStatusDto>> Reset(CancellationToken ct) =>
        Ok(await _liveTrackingService.ResetAsync(ct));

    [ControlApiKey]
    [EnableRateLimiting("live-control")]
    [HttpPut("poll-interval")]
    public ActionResult<LiveTrackingStatusDto> SetPollInterval([FromBody] LivePollIntervalRequestDto request)
    {
        if (request.PollIntervalSeconds < 1 || request.PollIntervalSeconds > 300)
        {
            return BadRequest(new { error = "pollIntervalSeconds must be between 1 and 300." });
        }
        return Ok(_liveTrackingService.SetPollInterval(request.PollIntervalSeconds));
    }

    [HttpGet("vehicles")]
    public async Task<ActionResult<List<VehicleUpdateDto>>> GetActiveVehicles(CancellationToken ct) =>
        Ok(await _liveTrackingService.GetActiveVehiclesAsync(ct));

    [HttpGet("vehicle-catalog")]
    public async Task<ActionResult<List<VehicleCatalogEntryDto>>> GetVehicleCatalog(CancellationToken ct) =>
        Ok(await _trackingService.GetVehicleCatalogAsync(ct));

    [HttpGet("vehicle-path")]
    public async Task<ActionResult<VehiclePathResponseDto>> GetVehiclePathByQuery(
        [FromQuery] string vehicleId,
        [FromQuery] int limit = 1000,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(vehicleId) || vehicleId.Trim().Length > 64)
        {
            return BadRequest(new { error = "Valid vehicleId query parameter is required." });
        }

        string dbMode = _mongoContext.IsLiveMongoConnected ? "mongodb" : "in-memory-fallback";
        var path = await _trackingService.GetVehiclePathAsync(vehicleId.Trim(), limit, ct);
        return Ok(path with { Database = dbMode });
    }

    [HttpGet("vehicles/{vehicleId}/path")]
    public async Task<ActionResult<VehiclePathResponseDto>> GetVehiclePath(
        string vehicleId,
        [FromQuery] int limit = 1000,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(vehicleId) || vehicleId.Trim().Length > 64)
        {
            return BadRequest(new { error = "Invalid vehicleId." });
        }

        string dbMode = _mongoContext.IsLiveMongoConnected ? "mongodb" : "in-memory-fallback";
        var path = await _trackingService.GetVehiclePathAsync(vehicleId.Trim(), limit, ct);
        return Ok(path with { Database = dbMode });
    }

    [HttpGet("fetch-logs")]
    public async Task<ActionResult<ApiFetchLogsResponseDto>> GetApiFetchLogs(
        [FromQuery] string? vehicleId = null,
        [FromQuery] int limit = 50,
        CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(vehicleId) && vehicleId.Trim().Length > 64)
        {
            return BadRequest(new { error = "Invalid vehicleId." });
        }

        var logs = await _trackingService.GetApiFetchLogsAsync(vehicleId, limit, ct);
        string dbMode = _mongoContext.IsLiveMongoConnected ? "mongodb" : "in-memory-fallback";
        return Ok(new ApiFetchLogsResponseDto(dbMode, logs.Count, logs));
    }

    [HttpGet("vehicles/{vehicleId}/location")]
    public async Task<ActionResult<VehicleUpdateDto>> GetVehicleLocation(string vehicleId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(vehicleId) || vehicleId.Length > 64)
        {
            return BadRequest(new { error = "Invalid vehicleId." });
        }

        var location = await _trackingService.GetLatestLocationAsync(vehicleId.Trim(), ct);
        if (location is null)
        {
            return NotFound(new { error = $"No live tracking data found for vehicle {vehicleId}" });
        }
        return Ok(location);
    }

    [HttpGet("vehicles/{vehicleId}/history")]
    public async Task<ActionResult<VehicleHistoryResponseDto>> GetVehicleHistory(
        string vehicleId,
        [FromQuery] int limit = 1000,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(vehicleId) || vehicleId.Length > 64)
        {
            return BadRequest(new { error = "Invalid vehicleId." });
        }

        string cleanId = vehicleId.Trim();
        var history = await _trackingService.GetTrajectoryHistoryAsync(cleanId, limit, ct);
        return Ok(new VehicleHistoryResponseDto(cleanId, history.Count, history));
    }

    [HttpGet("logs")]
    public async Task<ActionResult<CoordinateLogsResponseDto>> GetCoordinateLogs(
        [FromQuery] string? vehicleId = null,
        [FromQuery] int limit = 200,
        CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(vehicleId) && vehicleId.Trim().Length > 64)
        {
            return BadRequest(new { error = "Invalid vehicleId." });
        }

        var logs = await _trackingService.GetCoordinateLogsAsync(vehicleId, limit, ct);
        string dbMode = _mongoContext.IsLiveMongoConnected ? "mongodb" : "in-memory-fallback";
        return Ok(new CoordinateLogsResponseDto(dbMode, logs.Count, logs));
    }

    /// <summary>
    /// Fail-closed push webhook for SkyNav GPS payloads. Requires SKYNAV_WEBHOOK_SECRET in .env.
    /// </summary>
    [EnableRateLimiting("live-sync")]
    [HttpPost("webhook")]
    public async Task<ActionResult<LiveSyncResultDto>> IngestWebhook(CancellationToken ct)
    {
        var security = _securitySettings.CurrentValue;
        if (string.IsNullOrWhiteSpace(security.WebhookSecret))
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable, new
            {
                error = "Webhook ingestion is disabled until SKYNAV_WEBHOOK_SECRET is configured."
            });
        }

        string? provided = ControlApiKeyAttribute.ExtractProvidedSecret(Request);
        if (!ControlApiKeyAttribute.ConstantTimeSecretEquals(provided, security.WebhookSecret))
        {
            return Unauthorized(new { error = "Invalid or missing webhook authorization secret." });
        }

        int maxBytes = Math.Clamp(security.MaxWebhookBodyBytes, 1024, 5 * 1024 * 1024);
        if (Request.ContentLength is > 0 && Request.ContentLength.Value > maxBytes)
        {
            return StatusCode(StatusCodes.Status413PayloadTooLarge, new
            {
                error = $"Webhook payload exceeds {maxBytes} byte limit."
            });
        }

        using var ms = new MemoryStream();
        byte[] buffer = new byte[8192];
        int totalRead = 0;
        int read;
        while ((read = await Request.Body.ReadAsync(buffer, ct)) > 0)
        {
            totalRead += read;
            if (totalRead > maxBytes)
            {
                return StatusCode(StatusCodes.Status413PayloadTooLarge, new
                {
                    error = $"Webhook payload exceeds {maxBytes} byte limit."
                });
            }
            ms.Write(buffer, 0, read);
        }

        string rawJson = Encoding.UTF8.GetString(ms.ToArray());
        var result = await _liveTrackingService.IngestExternalPayloadAsync(rawJson, ct);
        if (!result.Success)
        {
            return BadRequest(result);
        }

        return Ok(result);
    }
}
