using System.Net;
using System.Text.Json;

namespace CaterpillarMHE.Api.Middleware;

public sealed class GlobalExceptionMiddleware
{
    private readonly RequestDelegate _next;
    private readonly ILogger<GlobalExceptionMiddleware> _logger;

    public GlobalExceptionMiddleware(RequestDelegate next, ILogger<GlobalExceptionMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "[ServerError] Unhandled exception for {Method} {Path}", context.Request.Method, context.Request.Path);

            int statusCode = ex switch
            {
                ArgumentException or FormatException => (int)HttpStatusCode.BadRequest,
                KeyNotFoundException => (int)HttpStatusCode.NotFound,
                _ => (int)HttpStatusCode.InternalServerError
            };

            context.Response.StatusCode = statusCode;
            context.Response.ContentType = "application/json";

            string payload = JsonSerializer.Serialize(new
            {
                error = string.IsNullOrWhiteSpace(ex.Message) ? "Internal Server Error" : ex.Message
            });

            await context.Response.WriteAsync(payload);
        }
    }
}
