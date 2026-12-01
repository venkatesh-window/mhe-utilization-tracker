using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using CaterpillarMHE.Api.Configuration;
using CaterpillarMHE.Api.Hubs;
using CaterpillarMHE.Api.Middleware;
using CaterpillarMHE.Api.Services;
using CaterpillarMHE.Application.Interfaces;
using CaterpillarMHE.Infrastructure;
using CaterpillarMHE.Infrastructure.Configuration;
using CaterpillarMHE.Infrastructure.External;
using CaterpillarMHE.Infrastructure.Persistence;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.Options;

var builder = WebApplication.CreateBuilder(args);

if (!builder.Environment.IsEnvironment("Testing"))
{
    var dotEnvEntries = DotEnvLoader.LoadFromSolutionRoot();
    if (dotEnvEntries.Count > 0)
    {
        var memorySource = new MemoryConfigurationSource { InitialData = dotEnvEntries };
        int envIdx = -1;
        for (int i = 0; i < builder.Configuration.Sources.Count; i++)
        {
            if (builder.Configuration.Sources[i] is EnvironmentVariablesConfigurationSource)
            {
                envIdx = i;
                break;
            }
        }

        if (envIdx >= 0)
        {
            builder.Configuration.Sources.Insert(envIdx, memorySource);
        }
        else
        {
            builder.Configuration.Sources.Add(memorySource);
        }
    }
}

string? portConfig = builder.Configuration["PORT"];
string? urlsConfig = builder.Configuration["ASPNETCORE_URLS"];
if (!string.IsNullOrWhiteSpace(portConfig) && string.IsNullOrWhiteSpace(urlsConfig))
{
    builder.WebHost.UseUrls($"http://0.0.0.0:{portConfig}");
}
else if (string.IsNullOrWhiteSpace(urlsConfig))
{
    builder.WebHost.UseUrls("http://0.0.0.0:5000");
}

string allowedOriginEnv = builder.Configuration["ALLOWED_ORIGIN"]
    ?? builder.Configuration["Cors:AllowedOrigins"]
    ?? "http://localhost:4200";
string[] allowedOrigins = allowedOriginEnv.Trim() == "*"
    ? ["*"]
    : allowedOriginEnv
        .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
        .Select(o => o.TrimEnd('/'))
        .Where(o => !string.IsNullOrWhiteSpace(o))
        .ToArray();

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddCors(options =>
{
    options.AddPolicy("FacilityCors", policy =>
    {
        if (allowedOrigins.Contains("*"))
        {
            policy.SetIsOriginAllowed(_ => true)
                  .AllowAnyHeader()
                  .AllowAnyMethod()
                  .AllowCredentials();
        }
        else
        {
            policy.WithOrigins(allowedOrigins)
                  .AllowAnyHeader()
                  .AllowAnyMethod()
                  .AllowCredentials();
        }
    });
});

builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("live-sync", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
    options.AddPolicy("live-control", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 30,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddSignalR()
    .AddJsonProtocol(options =>
    {
        options.PayloadSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
        options.PayloadSerializerOptions.Converters.Add(new JsonStringEnumConverter());
    });

builder.Services.AddHttpClient("SkyNav", client =>
{
    client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    AllowAutoRedirect = false,
    AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate,
    PooledConnectionLifetime = TimeSpan.FromMinutes(2)
});

builder.Services.AddSingleton<ISkyNavGpsClient>(sp =>
{
    var httpClient = sp.GetRequiredService<IHttpClientFactory>().CreateClient("SkyNav");
    var settings = sp.GetRequiredService<IOptionsMonitor<SkyNavSettings>>();
    var logger = sp.GetRequiredService<ILogger<SkyNavGpsClient>>();
    return new SkyNavGpsClient(httpClient, settings, logger);
});

builder.Services.AddCaterpillarInfrastructure(builder.Configuration);
builder.Services.AddSingleton<ITrackingNotificationPublisher, SignalRTrackingNotificationPublisher>();

bool isCliMode = args.Contains("--sync-live") || args.Contains("--reset-tracking");
if (!isCliMode)
{
    builder.Services.AddHostedService<TrackingBootstrapHostedService>();
}

var app = builder.Build();

if (isCliMode)
{
    await RunCliLiveCommandAsync(app.Services, args);
    return;
}

app.UseForwardedHeaders();
app.UseMiddleware<GlobalExceptionMiddleware>();
app.UseMiddleware<SecurityHeadersMiddleware>();
app.UseCors("FacilityCors");
app.UseRateLimiter();
app.MapGet("/", () => Results.Ok(new
{
    status = "ok",
    service = "Caterpillar MHE Tracking API",
    health = "/health"
}));
app.MapControllers();
app.MapHub<TrackingHub>("/hubs/tracking");

app.Run();

static async Task RunCliLiveCommandAsync(IServiceProvider services, string[] cliArgs)
{
    var mongo = services.GetRequiredService<MongoDbContext>();
    var roadService = services.GetRequiredService<IRoadNetworkService>();
    var trackingService = services.GetRequiredService<IVehicleTrackingService>();
    var liveService = services.GetRequiredService<ILiveTrackingService>();

    await mongo.InitializeAsync();
    await roadService.InitializeAsync();

    if (cliArgs.Contains("--reset-tracking"))
    {
        await trackingService.ResetTrackingAsync();
        Console.WriteLine("[CLI] Tracking state reset successfully (Road geometry preserved).");
        return;
    }

    var sync = await liveService.SyncOnceAsync();
    if (!sync.Success)
    {
        Console.Error.WriteLine($"[CLI] Live SkyNav sync failed: {sync.Error}");
        Environment.ExitCode = 1;
        return;
    }

    Console.WriteLine(
        $"[CLI] Live SkyNav sync complete. Fetched={sync.FetchedCount}, Ingested={sync.IngestedCount}, Skipped={sync.SkippedDuplicateCount}, Invalid={sync.InvalidCount}");
    foreach (var v in sync.Vehicles)
    {
        Console.WriteLine(
            $"  Vehicle={v.VehicleId} | GPS=[{v.RawLatitude:F6}, {v.RawLongitude:F6}] -> " +
            $"Road=[{v.RoadId ?? "NONE"}] {v.RoadName ?? "Off-Road"} @ [{v.Latitude:F6}, {v.Longitude:F6}] | Status={v.TrackingStatus}");
    }
}

public partial class Program;
