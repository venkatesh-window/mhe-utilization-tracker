using CaterpillarMHE.Application.Interfaces;
using CaterpillarMHE.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc;

namespace CaterpillarMHE.Api.Controllers;

[ApiController]
[Route("health")]
public sealed class HealthController : ControllerBase
{
    private readonly MongoDbContext _mongoContext;
    private readonly ILiveTrackingService _liveTrackingService;

    public HealthController(
        MongoDbContext mongoContext,
        ILiveTrackingService liveTrackingService)
    {
        _mongoContext = mongoContext;
        _liveTrackingService = liveTrackingService;
    }

    [HttpGet]
    public IActionResult GetHealth()
    {
        var live = _liveTrackingService.GetStatus();
        return Ok(new
        {
            status = "ok",
            system = "Caterpillar Intelligent Material Handler Tracking System",
            database = _mongoContext.IsLiveMongoConnected ? "mongodb" : "in-memory-fallback",
            liveTracking = new
            {
                provider = live.Provider,
                state = live.State.ToString(),
                isConfigured = live.IsConfigured,
                isPolling = live.IsPolling,
                targetHost = live.TargetHost,
                activeVehicles = live.ActiveVehicleCount
            },
            timestamp = DateTime.UtcNow.ToString("O")
        });
    }
}
