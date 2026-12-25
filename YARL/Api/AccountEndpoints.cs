using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Mvc;
using YARL.Accounts;

namespace YARL.Api;

internal sealed class Credentials
{
    public string? Username { get; init; }
    public string? Password { get; init; }
}

internal sealed record ProfileUpdate(string? DisplayName);

internal static class AccountEndpoints
{
    private const int MaxBytes = 4096;
    private const string PasswordPolicy = "password";

    public static void AddRateLimits(IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.AddPolicy(PasswordPolicy, context => RateLimitPartition.GetFixedWindowLimiter(
                context.Connection.RemoteIpAddress ?? IPAddress.None, _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 10,
                    Window = TimeSpan.FromMinutes(1)
                }));
            options.OnRejected = (context, _) => new ValueTask(
                ApiProblems.Error(429, "rate_limited", retryable: true).ExecuteAsync(context.HttpContext));
        });
    }

    public static void Map(WebApplication app, bool registration)
    {
        var group = app.MapGroup("/user");
        group.WithMetadata(new RequestSizeLimitAttribute(MaxBytes));
        group.AddEndpointFilter(async (context, next) =>
        {
            var http = context.HttpContext;
            http.Response.Headers.CacheControl = "no-store";
            var local = app.Environment.IsDevelopment() && http.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip);
            if (!http.Request.IsHttps && !local)
            {
                return ApiProblems.Error(403, "https_required");
            }
            if (http.Request.ContentLength > MaxBytes)
            {
                return ApiProblems.Error(413, "request_too_large");
            }
            try
            {
                return await next(context);
            }
            catch (BadHttpRequestException ex) when (ex.StatusCode == 413)
            {
                return ApiProblems.Error(413, "request_too_large");
            }
        });

        if (registration)
        {
            group.MapPost("/register", (HttpRequest request, AccountStore store) =>
                SignIn(request, store, register: true)).RequireRateLimiting(PasswordPolicy);
        }
        group.MapPost("/login", (HttpRequest request, AccountStore store) =>
            SignIn(request, store, register: false)).RequireRateLimiting(PasswordPolicy);
        group.MapPost("/profile", Profile);
        group.MapPatch("/update", Update);
        group.MapPost("/logout", Logout);
    }

    private static async Task<IResult> SignIn(HttpRequest request, AccountStore store, bool register)
    {
        var credentials = await Read(request, ApiJsonContext.Default.Credentials);
        if (credentials == null)
        {
            return ApiProblems.Error(400, "invalid_json");
        }
        if (credentials.Username is not { Length: >= 3 and <= 32 } username ||
            !username.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
        {
            return ApiProblems.Invalid("username", "invalid_username");
        }
        if (credentials.Password is not { } password || password.EnumerateRunes().Count() is < 15 or > 128)
        {
            return ApiProblems.Invalid("password", "invalid_password");
        }
        var session = register ? store.Register(username, password) : store.Login(username, password);
        if (session == null)
        {
            return register ? ApiProblems.Error(409, "username_taken") : ApiProblems.Error(401, "invalid_credentials");
        }
        return TypedResults.Ok(ApiEnvelope<Session>.Ok(session));
    }

    private static IResult Profile(HttpRequest request, AccountStore store)
    {
        if (Bearer(request) is not { } token || store.Authenticate(token) is not { } account)
        {
            return Unauthorized(request);
        }
        return TypedResults.Ok(ApiEnvelope<Account>.Ok(account));
    }

    private static async Task<IResult> Update(HttpRequest request, AccountStore store)
    {
        if (Bearer(request) is not { } token)
        {
            return Unauthorized(request);
        }
        var update = await Read(request, ApiJsonContext.Default.ProfileUpdate);
        if (update == null)
        {
            return ApiProblems.Error(400, "invalid_json");
        }
        if (update.DisplayName?.Trim() is not { Length: > 0 } name ||
            name.EnumerateRunes().Count() > 32 || name.Any(char.IsControl))
        {
            return ApiProblems.Invalid("displayName", "invalid_display_name");
        }
        if (store.Update(token, name) is not { } account)
        {
            return Unauthorized(request);
        }
        return TypedResults.Ok(ApiEnvelope<Account>.Ok(account));
    }

    private static IResult Logout(HttpRequest request, AccountStore store)
    {
        if (Bearer(request) is not { } token || !store.Logout(token))
        {
            return Unauthorized(request);
        }
        return TypedResults.NoContent();
    }

    private static string? Bearer(HttpRequest request)
    {
        var headers = request.Headers.Authorization;
        return headers.Count == 1 && AuthenticationHeaderValue.TryParse(headers[0], out var header) &&
               header.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase) &&
               header.Parameter is { Length: 64 } token && token.All(char.IsAsciiHexDigitLower)
            ? token : null;
    }

    private static IResult Unauthorized(HttpRequest request)
    {
        request.HttpContext.Response.Headers.WWWAuthenticate = "Bearer";
        return ApiProblems.Error(401, "session_expired");
    }

    private static async Task<T?> Read<T>(HttpRequest request, JsonTypeInfo<T> type) where T : class
    {
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out var contentType) ||
            !string.Equals(contentType.MediaType, "application/json", StringComparison.OrdinalIgnoreCase) ||
            (contentType.CharSet is { } charset && !charset.Trim('"').Equals("utf-8", StringComparison.OrdinalIgnoreCase)))
        {
            return null;
        }
        try
        {
            return await JsonSerializer.DeserializeAsync(request.Body, type, request.HttpContext.RequestAborted);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
