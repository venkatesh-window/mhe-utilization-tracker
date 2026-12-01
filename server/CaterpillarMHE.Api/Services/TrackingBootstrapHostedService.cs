using CaterpillarMHE.Application.Interfaces;
using CaterpillarMHE.Infrastructure.Configuration;
using CaterpillarMHE.Infrastructure.Persistence;
using Microsoft.Extensions.Options;

namespace CaterpillarMHE.Api.Services;

public sealed class TrackingBootstrapHostedService : IHostedService
{
    private readonly MongoDbContext _mongoDbContext;
    private readonly IRoadNetworkService _roadNetworkService;
    private readonly ILiveTrackingService _liveTrackingService;
    private readonly IOptionsMonitor<SkyNavSettings> _skyNavSettings;
    private readonly ILogger<TrackingBootstrapHostedService> _logger;

    public TrackingBootstrapHostedService(
        MongoDbContext mongoDbContext,
        IRoadNetworkService roadNetworkService,
        ILiveTrackingService liveTrackingService,
        IOptionsMonitor<SkyNavSettings> skyNavSettings,
        ILogger<TrackingBootstrapHostedService> logger)
    {
        _mongoDbContext = mongoDbContext;
        _roadNetworkService = roadNetworkService;
        _liveTrackingService = liveTrackingService;
        _skyNavSettings = skyNavSettings;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        await _mongoDbContext.InitializeAsync(cancellationToken);
        await _roadNetworkService.InitializeAsync(cancellationToken);

        var status = _liveTrackingService.GetStatus();
        if (status.IsConfigured && _skyNavSettings.CurrentValue.AutoStart)
        {
            await _liveTrackingService.StartAsync(ct: cancellationToken);
            _logger.LogInformation(
                "Started live SkyNav GPS polling against {Host} every {Interval}s.",
                status.TargetHost,
                status.PollIntervalSeconds);
        }
        else if (!status.IsConfigured)
        {
            _logger.LogWarning("Live SkyNav GPS feed is awaiting configuration in .env ({Reason}).", status.LastError);
        }
        else
        {
            _logger.LogInformation("Live SkyNav GPS feed ready for host {Host} (AutoStart=false).", status.TargetHost);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _liveTrackingService.Stop();
        return Task.CompletedTask;
    }
}
