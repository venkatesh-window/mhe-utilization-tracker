using CaterpillarMHE.Api.Filters;
using CaterpillarMHE.Application.DTOs;
using CaterpillarMHE.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace CaterpillarMHE.Api.Controllers;

[ApiController]
[Route("api/tracking")]
public sealed class TrackingController : ControllerBase
{
    private readonly IVehicleTrackingService _trackingService;

    public TrackingController(IVehicleTrackingService trackingService)
    {
        _trackingService = trackingService;
    }

    [HttpGet("vehicles")]
    public async Task<ActionResult<List<VehicleUpdateDto>>> GetAllVehicles(CancellationToken ct)
    {
        var vehicles = await _trackingService.GetAllLatestLocationsAsync(ct);
        return Ok(vehicles);
    }

    [HttpGet("{vehicleId}/location")]
    public async Task<ActionResult<VehicleUpdateDto>> GetVehicleLocation(string vehicleId, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(vehicleId) || vehicleId.Length > 64)
        {
            return BadRequest(new { error = "Invalid vehicleId." });
        }

        var location = await _trackingService.GetLatestLocationAsync(vehicleId.Trim(), ct);
        if (location is null)
        {
            return NotFound(new { error = $"No tracking data found for vehicle {vehicleId}" });
        }
        return Ok(location);
    }

    [HttpGet("{vehicleId}/history")]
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

    [HttpGet("{vehicleId}/observations")]
    public async Task<IActionResult> GetRawObservations(
        string vehicleId,
        [FromQuery] int limit = 500,
        [FromQuery] bool excludeDuplicates = false,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(vehicleId) || vehicleId.Length > 64)
        {
            return BadRequest(new { error = "Invalid vehicleId." });
        }

        string cleanId = vehicleId.Trim();
        var observations = await _trackingService.GetRawObservationsAsync(cleanId, limit, excludeDuplicates, ct);
        return Ok(new { vehicleId = cleanId, count = observations.Count, observations });
    }

    [ControlApiKey]
    [HttpPost("observation")]
    public async Task<ActionResult<VehicleUpdateDto>> PostObservation(
        [FromBody] ObservationRequestDto request,
        CancellationToken ct)
    {
        if (!request.Latitude.HasValue || !request.Longitude.HasValue ||
            double.IsNaN(request.Latitude.Value) || double.IsNaN(request.Longitude.Value) ||
            double.IsInfinity(request.Latitude.Value) || double.IsInfinity(request.Longitude.Value))
        {
            return BadRequest(new { error = "Valid numerical latitude and longitude are required" });
        }

        var normalized = new ObservationRequestDto
        {
            VehicleId = string.IsNullOrWhiteSpace(request.VehicleId) ? "MH001" : request.VehicleId.Trim(),
            Latitude = request.Latitude,
            Longitude = request.Longitude,
            Speed = request.Speed ?? 3.5,
            Heading = request.Heading ?? 0.0,
            Accuracy = request.Accuracy ?? 3.0,
            Timestamp = string.IsNullOrWhiteSpace(request.Timestamp) ? DateTime.UtcNow.ToString("O") : request.Timestamp
        };

        var result = await _trackingService.ProcessObservationAsync(normalized, ct);
        return StatusCode(StatusCodes.Status201Created, result);
    }
}
