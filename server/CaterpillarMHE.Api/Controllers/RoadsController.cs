using CaterpillarMHE.Api.Filters;
using CaterpillarMHE.Application.DTOs;
using CaterpillarMHE.Application.Interfaces;
using Microsoft.AspNetCore.Mvc;

namespace CaterpillarMHE.Api.Controllers;

[ApiController]
[Route("api/roads")]
public sealed class RoadsController : ControllerBase
{
    private readonly IRoadNetworkService _roadNetworkService;

    public RoadsController(IRoadNetworkService roadNetworkService)
    {
        _roadNetworkService = roadNetworkService;
    }

    [HttpGet]
    public async Task<ActionResult<List<RoadDto>>> GetRoads(CancellationToken ct)
    {
        var roads = await _roadNetworkService.GetAllRoadsAsync(ct);
        return Ok(roads);
    }

    [HttpGet("landmarks")]
    public async Task<IActionResult> GetLandmarks(CancellationToken ct)
    {
        var landmarks = await _roadNetworkService.GetLandmarksAsync(ct);
        return Ok(landmarks);
    }

    [ControlApiKey]
    [HttpPost]
    public async Task<ActionResult<RoadDto>> CreateRoad([FromBody] CreateRoadRequestDto request, CancellationToken ct)
    {
        var created = await _roadNetworkService.CreateRoadAsync(request, ct);
        return StatusCode(StatusCodes.Status201Created, created);
    }

    [ControlApiKey]
    [HttpPut("{roadId}")]
    public async Task<ActionResult<RoadDto>> UpdateRoad(
        string roadId,
        [FromBody] UpdateRoadRequestDto request,
        CancellationToken ct)
    {
        var updated = await _roadNetworkService.UpdateRoadAsync(roadId, request, ct);
        return Ok(updated);
    }

    [ControlApiKey]
    [HttpDelete("{roadId}")]
    public async Task<IActionResult> DeleteRoad(string roadId, CancellationToken ct)
    {
        await _roadNetworkService.DeleteRoadAsync(roadId, ct);
        return Ok(new { message = $"Road {roadId} deleted successfully" });
    }
}
