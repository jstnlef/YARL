using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace YARL.Api;

internal static class ApiRateLimits
{
    public const string Password = "password";
    public const string Ranked = "ranked";

    public static void Configure(RateLimiterOptions options)
    {
        options.AddConcurrencyLimiter(Ranked, limit => limit.PermitLimit = 4);
        options.AddPolicy(Password, context => RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress ?? IPAddress.None, _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1)
            }));
        options.OnRejected = (context, _) => new ValueTask(
            ApiProblems.Error(429, "rate_limited", retryable: true).ExecuteAsync(context.HttpContext));
    }
}
