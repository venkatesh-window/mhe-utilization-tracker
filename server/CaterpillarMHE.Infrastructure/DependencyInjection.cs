using System.Globalization;
using CaterpillarMHE.Application.Interfaces;
using CaterpillarMHE.Application.Services;
using CaterpillarMHE.Infrastructure.Configuration;
using CaterpillarMHE.Infrastructure.Data;
using CaterpillarMHE.Infrastructure.Persistence;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace CaterpillarMHE.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddCaterpillarInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<MongoDbSettings>(opts =>
        {
            configuration.GetSection(MongoDbSettings.SectionName).Bind(opts);
            string? envMongo = Environment.GetEnvironmentVariable("MONGODB_URI") ?? configuration["MONGODB_URI"];
            if (!string.IsNullOrWhiteSpace(envMongo))
            {
                opts.ConnectionString = envMongo.Trim();
            }
        });

        services.Configure<DataFilesSettings>(
            configuration.GetSection(DataFilesSettings.SectionName));

        services.Configure<SkyNavSettings>(opts =>
        {
            configuration.GetSection(SkyNavSettings.SectionName).Bind(opts);
            ApplyStringSetting(configuration, "SKYNAV_API_URL", v => opts.ApiUrl = v);
            ApplyStringSetting(configuration, "SKYNAV_AUTHORIZATION_KEY", v => opts.AuthorizationKey = v);
            ApplyStringSetting(configuration, "SKYNAV_AUTH_HEADER", v => opts.AuthHeader = v);
            ApplyStringSetting(configuration, "SKYNAV_AUTH_SCHEME", v => opts.AuthScheme = v, allowEmptyWhenSet: true);
            ApplyStringSetting(configuration, "SKYNAV_EXTRA_HEADERS_JSON", v => opts.ExtraHeadersJson = v);
            ApplyStringSetting(configuration, "SKYNAV_HTTP_METHOD", v => opts.HttpMethod = v);
            ApplyStringSetting(configuration, "SKYNAV_REQUEST_BODY", v => opts.RequestBody = v);
            ApplyStringSetting(configuration, "SKYNAV_SPEED_UNIT", v => opts.SpeedUnit = v);
            ApplyStringSetting(configuration, "SKYNAV_TIMEZONE_OFFSET", v => opts.TimezoneOffset = v);
            ApplyStringSetting(configuration, "SKYNAV_DEFAULT_VEHICLE_ID", v => opts.DefaultVehicleId = v);
            ApplyStringSetting(configuration, "SKYNAV_VEHICLE_MAP", v => opts.VehicleMap = v);
            ApplyStringSetting(configuration, "SKYNAV_VEHICLE_FILTER", v => opts.VehicleFilter = v);
            ApplyStringSetting(configuration, "SKYNAV_ALLOWED_HOSTS", v => opts.AllowedHosts = v);

            string? pollRaw = Environment.GetEnvironmentVariable("SKYNAV_POLL_INTERVAL_SECONDS") ?? configuration["SKYNAV_POLL_INTERVAL_SECONDS"];
            if (int.TryParse(pollRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int pollSec))
            {
                opts.PollIntervalSeconds = pollSec;
            }
            string? timeoutRaw = Environment.GetEnvironmentVariable("SKYNAV_TIMEOUT_SECONDS") ?? configuration["SKYNAV_TIMEOUT_SECONDS"];
            if (int.TryParse(timeoutRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out int timeoutSec))
            {
                opts.TimeoutSeconds = timeoutSec;
            }
            string? autoStartRaw = Environment.GetEnvironmentVariable("SKYNAV_AUTO_START") ?? configuration["SKYNAV_AUTO_START"];
            if (bool.TryParse(autoStartRaw, out bool autoStart))
            {
                opts.AutoStart = autoStart;
            }
        });

        services.Configure<ApiSecuritySettings>(opts =>
        {
            configuration.GetSection(ApiSecuritySettings.SectionName).Bind(opts);
            ApplyStringSetting(configuration, "SKYNAV_WEBHOOK_SECRET", v => opts.WebhookSecret = v);
            ApplyStringSetting(configuration, "APP_CONTROL_API_KEY", v => opts.ControlApiKey = v);
        });

        services.AddSingleton<MongoDbContext>();
        services.AddSingleton<IRoadRepository, MongoRoadRepository>();
        services.AddSingleton<IGpsObservationRepository, MongoGpsObservationRepository>();
        services.AddSingleton<IVehicleStateRepository, MongoVehicleStateRepository>();
        services.AddSingleton<ITrackingHistoryRepository, MongoTrackingHistoryRepository>();
        services.AddSingleton<IGpsApiFetchLogRepository, MongoGpsApiFetchLogRepository>();
        services.AddSingleton<IFacilityDataProvider, FileFacilityDataProvider>();

        services.AddSingleton<IRoadNetworkService, RoadNetworkService>();
        services.AddSingleton<IVehicleTrackingService, VehicleTrackingService>();
        services.AddSingleton<ILiveTrackingService, LiveTrackingService>();

        return services;
    }

    private static void ApplyStringSetting(IConfiguration configuration, string key, Action<string> assign, bool allowEmptyWhenSet = false)
    {
        string? raw = Environment.GetEnvironmentVariable(key) ?? configuration[key];
        if (raw is null) return;

        if (allowEmptyWhenSet || !string.IsNullOrWhiteSpace(raw))
        {
            assign(raw.Trim());
        }
    }
}
