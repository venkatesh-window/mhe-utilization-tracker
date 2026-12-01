using CaterpillarMHE.Application.Algorithms;
using CaterpillarMHE.Application.DTOs;
using CaterpillarMHE.Application.Interfaces;
using CaterpillarMHE.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace CaterpillarMHE.Application.Services;

public sealed class RoadNetworkService : IRoadNetworkService
{
    private readonly IRoadRepository _roadRepository;
    private readonly IFacilityDataProvider _dataProvider;
    private readonly ITrackingNotificationPublisher _publisher;
    private readonly ILogger<RoadNetworkService> _logger;
    private readonly RoadNetworkGraph _graph = new();
    private readonly SemaphoreSlim _graphLock = new(1, 1);

    public RoadNetworkService(
        IRoadRepository roadRepository,
        IFacilityDataProvider dataProvider,
        ITrackingNotificationPublisher publisher,
        ILogger<RoadNetworkService> logger)
    {
        _roadRepository = roadRepository;
        _dataProvider = dataProvider;
        _publisher = publisher;
        _logger = logger;
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await _graphLock.WaitAsync(ct);
        try
        {
            var roads = await _roadRepository.GetAllSortedAsync(ct);
            if (roads.Count == 0)
            {
                _logger.LogInformation("No roads found in database. Seeding exact plant roads from roads.json...");
                roads = await SeedFromConfigFileAsync(ct);
            }

            _logger.LogInformation("Building road network graph with {RoadCount} roads...", roads.Count);
            _graph.Build(roads);
            _logger.LogInformation("Road network graph built with {SegmentCount} segments.", _graph.GetAllSegments().Count);
        }
        finally
        {
            _graphLock.Release();
        }
    }

    private async Task<List<Road>> SeedFromConfigFileAsync(CancellationToken ct)
    {
        var seedData = await _dataProvider.LoadSeedRoadsAsync(ct);
        await _roadRepository.DeleteAllAsync(ct);

        foreach (var roadItem in seedData)
        {
            var validation = RoadGeometry.ValidateRoadGeometry(roadItem);
            if (!validation.Valid)
            {
                _logger.LogWarning("Seed road {RoadId} failed validation: {Errors}", roadItem.RoadId, string.Join("; ", validation.Errors));
            }
            await _roadRepository.UpsertByRoadIdAsync(roadItem, ct);
        }

        return await _roadRepository.GetAllSortedAsync(ct);
    }

    private async Task RebuildGraphAndNotifyAsync(CancellationToken ct)
    {
        var roads = await _roadRepository.GetAllSortedAsync(ct);
        _graph.Build(roads);

        var dtos = roads.Select(RoadDto.FromEntity).ToList();
        await _publisher.PublishRoadsUpdatedAsync(dtos, ct);
    }

    public async Task<List<RoadDto>> GetAllRoadsAsync(CancellationToken ct = default)
    {
        var roads = await _roadRepository.GetAllSortedAsync(ct);
        return roads.Select(RoadDto.FromEntity).ToList();
    }

    public async Task<RoadDto?> GetRoadByIdAsync(string roadId, CancellationToken ct = default)
    {
        var road = await _roadRepository.GetByRoadIdAsync(roadId, ct);
        return road is null ? null : RoadDto.FromEntity(road);
    }

    public async Task<RoadDto> CreateRoadAsync(CreateRoadRequestDto request, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(request.RoadId))
        {
            throw new ArgumentException("roadId is required.");
        }

        var existing = await _roadRepository.GetByRoadIdAsync(request.RoadId.Trim(), ct);
        if (existing is not null)
        {
            throw new ArgumentException($"Road with ID {request.RoadId} already exists.");
        }

        var entity = new Road
        {
            Id = request.Id ?? request.RoadId.Trim(),
            RoadId = request.RoadId.Trim(),
            Name = request.Name ?? request.RoadName.Trim(),
            RoadName = request.RoadName.Trim(),
            Points = request.Points,
            Directionality = request.Directionality,
            FlowDirection = request.FlowDirection,
            Description = request.Description,
            ConnectedRoads = request.ConnectedRoads ?? [],
            NoTruckZone = request.NoTruckZone,
            CreatedAt = DateTime.UtcNow,
            UpdatedAt = DateTime.UtcNow
        };

        var validation = RoadGeometry.ValidateRoadGeometry(entity);
        if (!validation.Valid)
        {
            throw new ArgumentException($"Invalid road geometry: {string.Join("; ", validation.Errors)}");
        }

        await _graphLock.WaitAsync(ct);
        try
        {
            var created = await _roadRepository.CreateAsync(entity, ct);
            await RebuildGraphAndNotifyAsync(ct);
            return RoadDto.FromEntity(created);
        }
        finally
        {
            _graphLock.Release();
        }
    }

    public async Task<RoadDto> UpdateRoadAsync(string roadId, UpdateRoadRequestDto request, CancellationToken ct = default)
    {
        await _graphLock.WaitAsync(ct);
        try
        {
            var existing = await _roadRepository.GetByRoadIdAsync(roadId, ct)
                ?? throw new KeyNotFoundException($"Road with ID {roadId} not found");

            var updated = new Road
            {
                ObjectId = existing.ObjectId,
                Id = existing.Id ?? existing.RoadId,
                RoadId = existing.RoadId,
                Name = request.RoadName?.Trim() ?? existing.Name ?? existing.RoadName,
                RoadName = request.RoadName?.Trim() ?? existing.RoadName,
                Points = request.Points ?? existing.Points,
                Directionality = request.Directionality ?? existing.Directionality,
                FlowDirection = request.FlowDirection ?? existing.FlowDirection,
                Description = request.Description ?? existing.Description,
                ConnectedRoads = request.ConnectedRoads ?? existing.ConnectedRoads,
                NoTruckZone = request.NoTruckZone ?? existing.NoTruckZone,
                CreatedAt = existing.CreatedAt,
                UpdatedAt = DateTime.UtcNow
            };

            if (request.Points is not null)
            {
                var validation = RoadGeometry.ValidateRoadGeometry(updated);
                if (!validation.Valid)
                {
                    throw new ArgumentException($"Invalid road geometry update: {string.Join("; ", validation.Errors)}");
                }
            }

            var saved = await _roadRepository.UpdateByRoadIdAsync(roadId, updated, ct)
                ?? throw new KeyNotFoundException($"Road with ID {roadId} not found");

            await RebuildGraphAndNotifyAsync(ct);
            return RoadDto.FromEntity(saved);
        }
        finally
        {
            _graphLock.Release();
        }
    }

    public async Task DeleteRoadAsync(string roadId, CancellationToken ct = default)
    {
        await _graphLock.WaitAsync(ct);
        try
        {
            bool deleted = await _roadRepository.DeleteByRoadIdAsync(roadId, ct);
            if (!deleted)
            {
                throw new KeyNotFoundException($"Road with ID {roadId} not found");
            }

            await RebuildGraphAndNotifyAsync(ct);
        }
        finally
        {
            _graphLock.Release();
        }
    }

    public Task<FacilityLandmarksDataset> GetLandmarksAsync(CancellationToken ct = default) =>
        _dataProvider.LoadLandmarksAsync(ct);

    public RoadNetworkGraph GetGraph() => _graph;
}
