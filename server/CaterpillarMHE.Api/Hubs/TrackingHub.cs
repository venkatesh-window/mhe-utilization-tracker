using CaterpillarMHE.Application.DTOs;
using CaterpillarMHE.Application.Interfaces;
using Microsoft.AspNetCore.SignalR;

namespace CaterpillarMHE.Api.Hubs;

public sealed class TrackingHub : Hub
{
    private readonly IRoadNetworkService _roadNetworkService;
    private readonly ILiveTrackingService _liveTrackingService;
    private readonly IVehicleTrackingService _vehicleTrackingService;
    private readonly ILogger<TrackingHub> _logger;

    public TrackingHub(
        IRoadNetworkService roadNetworkService,
        ILiveTrackingService liveTrackingService,
        IVehicleTrackingService vehicleTrackingService,
        ILogger<TrackingHub> logger)
    {
        _roadNetworkService = roadNetworkService;
        _liveTrackingService = liveTrackingService;
        _vehicleTrackingService = vehicleTrackingService;
        _logger = logger;
    }

    public override async Task OnConnectedAsync()
    {
        _logger.LogInformation("[SignalR] Client connected: {ConnectionId}", Context.ConnectionId);

        try
        {
            var roads = await _roadNetworkService.GetAllRoadsAsync(Context.ConnectionAborted);
            await Clients.Caller.SendAsync("roads:init", roads, Context.ConnectionAborted);

            var liveStatus = _liveTrackingService.GetStatus();
            await Clients.Caller.SendAsync("live:status", liveStatus, Context.ConnectionAborted);

            var activeVehicles = await _vehicleTrackingService.GetAllLatestLocationsAsync(Context.ConnectionAborted);
            await Clients.Caller.SendAsync("vehicles:init", activeVehicles, Context.ConnectionAborted);
            foreach (var veh in activeVehicles)
            {
                await Clients.Caller.SendAsync("vehicle:update", veh, Context.ConnectionAborted);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[SignalR] Error sending initial payload to {ConnectionId}", Context.ConnectionId);
        }

        await base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _logger.LogInformation("[SignalR] Client disconnected: {ConnectionId}", Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }

    public Task<LiveTrackingStatusDto> StartLiveTracking(int? pollIntervalSeconds = null) =>
        _liveTrackingService.StartAsync(pollIntervalSeconds);

    public LiveTrackingStatusDto StopLiveTracking() =>
        _liveTrackingService.Stop();

    public Task<LiveSyncResultDto> SyncLiveNow() =>
        _liveTrackingService.SyncOnceAsync();

    public Task<LiveTrackingStatusDto> ResetLiveTracking() =>
        _liveTrackingService.ResetAsync();

    public LiveTrackingStatusDto SetPollInterval(int seconds) =>
        _liveTrackingService.SetPollInterval(seconds);

    public async Task<HubAckDto<VehicleUpdateDto>> SendTrackingObservation(ObservationRequestDto data)
    {
        try
        {
            var obs = new ObservationRequestDto
            {
                VehicleId = string.IsNullOrWhiteSpace(data.VehicleId) ? "MH001" : data.VehicleId.Trim(),
                Latitude = data.Latitude,
                Longitude = data.Longitude,
                Speed = data.Speed ?? 3.5,
                Heading = data.Heading ?? 0.0,
                Accuracy = data.Accuracy ?? 3.0,
                Timestamp = string.IsNullOrWhiteSpace(data.Timestamp) ? DateTime.UtcNow.ToString("O") : data.Timestamp
            };

            var result = await _vehicleTrackingService.ProcessObservationAsync(obs);
            return new HubAckDto<VehicleUpdateDto>(true, result);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[SignalR] SendTrackingObservation error");
            return new HubAckDto<VehicleUpdateDto>(false, Error: ex.Message);
        }
    }

    public Task SubscribeVehicle(string vehicleId) =>
        Groups.AddToGroupAsync(Context.ConnectionId, $"vehicle:{vehicleId}");

    public Task UnsubscribeVehicle(string vehicleId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, $"vehicle:{vehicleId}");

    public Task SubscribeFacility(string facilityId) =>
        Groups.AddToGroupAsync(Context.ConnectionId, $"facility:{facilityId}");

    public Task UnsubscribeFacility(string facilityId) =>
        Groups.RemoveFromGroupAsync(Context.ConnectionId, $"facility:{facilityId}");
}

public sealed class SignalRTrackingNotificationPublisher : ITrackingNotificationPublisher
{
    private readonly IHubContext<TrackingHub> _hubContext;

    public SignalRTrackingNotificationPublisher(IHubContext<TrackingHub> hubContext)
    {
        _hubContext = hubContext;
    }

    public Task PublishRoadsUpdatedAsync(List<RoadDto> roads, CancellationToken ct = default) =>
        _hubContext.Clients.All.SendAsync("roads:updated", roads, ct);

    public Task PublishLiveTrackingStatusAsync(LiveTrackingStatusDto status, CancellationToken ct = default) =>
        _hubContext.Clients.All.SendAsync("live:status", status, ct);

    public Task PublishVehicleUpdateAsync(VehicleUpdateDto update, CancellationToken ct = default) =>
        _hubContext.Clients.All.SendAsync("vehicle:update", update, ct);

    public Task PublishTrackingResetAsync(string? vehicleId, CancellationToken ct = default) =>
        _hubContext.Clients.All.SendAsync("tracking:reset", new TrackingResetEventDto(vehicleId), ct);
}
