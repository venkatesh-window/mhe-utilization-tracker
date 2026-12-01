using System.Security.Cryptography;
using System.Text;
using CaterpillarMHE.Infrastructure.Configuration;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.Extensions.Options;

namespace CaterpillarMHE.Api.Filters;

/// <summary>
/// Protects sensitive mutating/control endpoints with constant-time key verification
/// when APP_CONTROL_API_KEY is configured in .env.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class ControlApiKeyAttribute : Attribute, IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var security = context.HttpContext.RequestServices
            .GetRequiredService<IOptionsMonitor<ApiSecuritySettings>>()
            .CurrentValue;

        if (string.IsNullOrWhiteSpace(security.ControlApiKey))
        {
            await next();
            return;
        }

        string? provided = ExtractProvidedSecret(context.HttpContext.Request);
        if (!ConstantTimeSecretEquals(provided, security.ControlApiKey))
        {
            context.Result = new UnauthorizedObjectResult(new
            {
                error = "Unauthorized. Provide a valid X-Api-Key header."
            });
            return;
        }

        await next();
    }

    internal static string? ExtractProvidedSecret(HttpRequest request)
    {
        if (request.Headers.TryGetValue("X-Api-Key", out var apiKeyVal) &&
            !string.IsNullOrWhiteSpace(apiKeyVal))
        {
            return apiKeyVal.ToString().Trim();
        }

        if (request.Headers.TryGetValue("X-Webhook-Secret", out var webhookVal) &&
            !string.IsNullOrWhiteSpace(webhookVal))
        {
            return webhookVal.ToString().Trim();
        }

        if (request.Headers.TryGetValue("Authorization", out var authVal))
        {
            string raw = authVal.ToString().Trim();
            if (raw.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            {
                return raw[7..].Trim();
            }
            if (!string.IsNullOrEmpty(raw))
            {
                return raw;
            }
        }

        return null;
    }

    internal static bool ConstantTimeSecretEquals(string? provided, string expected)
    {
        if (string.IsNullOrWhiteSpace(provided) || string.IsNullOrWhiteSpace(expected))
        {
            return false;
        }

        byte[] providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(provided.Trim()));
        byte[] expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expected.Trim()));
        return CryptographicOperations.FixedTimeEquals(providedHash, expectedHash);
    }
}
