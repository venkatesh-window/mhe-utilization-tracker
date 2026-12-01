using System.Text.Json;
using System.Text.Json.Serialization;
using CaterpillarMHE.Application.Interfaces;
using CaterpillarMHE.Domain.Entities;
using CaterpillarMHE.Infrastructure.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace CaterpillarMHE.Infrastructure.Data;

public sealed class FileFacilityDataProvider : IFacilityDataProvider
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly DataFilesSettings _settings;
    private readonly string _basePath;

    public FileFacilityDataProvider(
        IOptions<DataFilesSettings> settings,
        IHostEnvironment hostEnvironment)
    {
        _settings = settings.Value;
        _basePath = hostEnvironment.ContentRootPath;
    }

    private string ResolvePath(string configuredPath)
    {
        if (Path.IsPathRooted(configuredPath)) return configuredPath;

        string fromContentRoot = Path.GetFullPath(Path.Combine(_basePath, configuredPath));
        if (File.Exists(fromContentRoot)) return fromContentRoot;

        string fromAppBase = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, configuredPath));
        return File.Exists(fromAppBase) ? fromAppBase : fromContentRoot;
    }

    public async Task<List<Road>> LoadSeedRoadsAsync(CancellationToken ct = default)
    {
        string path = ResolvePath(_settings.RoadsJsonPath);
        await using var stream = File.OpenRead(path);
        var roads = await JsonSerializer.DeserializeAsync<List<Road>>(stream, JsonOptions, ct) ?? [];
        foreach (var r in roads)
        {
            if (string.IsNullOrWhiteSpace(r.RoadId) && !string.IsNullOrWhiteSpace(r.Id))
                r.RoadId = r.Id;
            if (string.IsNullOrWhiteSpace(r.RoadName) && !string.IsNullOrWhiteSpace(r.Name))
                r.RoadName = r.Name;
        }
        return roads;
    }

    public async Task<FacilityLandmarksDataset> LoadLandmarksAsync(CancellationToken ct = default)
    {
        string path = ResolvePath(_settings.LandmarksJsonPath);
        await using var stream = File.OpenRead(path);
        return await JsonSerializer.DeserializeAsync<FacilityLandmarksDataset>(stream, JsonOptions, ct)
               ?? new FacilityLandmarksDataset();
    }
}
