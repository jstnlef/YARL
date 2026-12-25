using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using YARL.Accounts;
using YARL.Api;
using YARL.Provider;

namespace YARL.Tests.Api;

public sealed class AccountEndpointsTests(TestApiFactory factory) : IClassFixture<TestApiFactory>, IDisposable
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.FromUnixTimeSeconds(1800000000);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock _clock = new();
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private readonly string _password = Guid.NewGuid().ToString();
    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;
    private string Database => Path.Combine(_root.FullName, "provider.sqlite");

    public void Dispose() => _root.Delete(true);

    private WebApplicationFactory<Program> Provider(bool registration = true, string? path = null) =>
        factory.WithWebHostBuilder(builder =>
        {
            const string flags = ProviderMetadataOptions.SectionName + ":Capabilities:";
            builder.UseSetting("Leaderboards:StandingsDatabase", path ?? Database);
            builder.UseSetting(flags + "SupportsAccounts", "true");
            builder.UseSetting(flags + "SupportsAccountRegistration", registration.ToString());
            builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(_clock));
        });

    private static HttpClient Client(WebApplicationFactory<Program> server) =>
        server.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    private Task<HttpResponseMessage> SignIn(HttpClient client, string path = "register",
        string username = "Player_1", string? password = null) =>
        client.PostAsJsonAsync("/user/" + path, new { username, password = password ?? _password }, Cancellation);

    private static Task<HttpResponseMessage> Send(HttpClient client, string path, string? token, string? name = null)
    {
        var request = new HttpRequestMessage(name == null ? HttpMethod.Post : HttpMethod.Patch, "/user/" + path);
        if (token != null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        if (name != null)
        {
            request.Content = JsonContent.Create(new { displayName = name, accountId = "another-player" });
        }
        return client.SendAsync(request, Cancellation);
    }

    private static async Task<T> Success<T>(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var result = await response.Content.ReadFromJsonAsync<ApiEnvelope<T>>(Cancellation);
        Assert.NotNull(result);
        Assert.True(result.Success);
        return result.Data;
    }

    private static async Task Error(HttpResponseMessage response, int status, string code)
    {
        Assert.Equal(status, (int) response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var error = await response.Content.ReadFromJsonAsync<JsonElement>(Cancellation);
        Assert.Equal(code, error.GetProperty("code").GetString());
        Assert.Equal(status == 429, error.GetProperty("retryable").GetBoolean());
    }

    [Fact]
    public async Task AccountRoutesAreOptIn()
    {
        using var client = Client(factory);
        Assert.Equal(HttpStatusCode.NotFound, (await SignIn(client)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await SignIn(client, "login")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Send(client, "profile", null)).StatusCode);
    }

    [Fact]
    public async Task StableIdentityAndSessionSurviveRestartWithRegistrationClosed()
    {
        Session session;
        using (var server = Provider())
        using (var client = Client(server))
        {
            var info = await client.GetFromJsonAsync<ApiEnvelope<ProviderInfoResponse>>("/provider/info", Cancellation);
            Assert.True(info!.Data.Capabilities.SupportsAccounts);
            Assert.True(info.Data.Capabilities.SupportsAccountRegistration);
            Assert.False(info.Data.Capabilities.SupportsReplayUpload);
            session = await Success<Session>(await SignIn(client));
            Assert.Equal("Player_1", session.Account.DisplayName);
            Assert.NotEqual(session.Account.DisplayName, session.Account.AccountId);
            Assert.Equal(_clock.Now.AddDays(30), session.ExpiresAt);
            await Error(await SignIn(client, username: "PLAYER_1"), 409, "username_taken");
            var updated = await Success<Account>(await Send(client, "update", session.Token, "  🎸 Guitar  "));
            Assert.Equal(new Account(session.Account.AccountId, "🎸 Guitar"), updated);
        }

        using var reopened = Provider(registration: false);
        using var second = Client(reopened);
        Assert.Equal(HttpStatusCode.NotFound, (await SignIn(second)).StatusCode);
        var profile = await Success<Account>(await Send(second, "profile", session.Token));
        Assert.Equal(new Account(session.Account.AccountId, "🎸 Guitar"), profile);
        var login = await Success<Session>(await SignIn(second, "login", "player_1"));
        Assert.Equal(profile, login.Account);
        Assert.NotEqual(session.Token, login.Token);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(second, "logout", session.Token)).StatusCode);
        await Error(await Send(second, "profile", session.Token), 401, "session_expired");
        await Error(await Send(second, "update", session.Token, "Changed"), 401, "session_expired");
        Assert.Equal(profile, await Success<Account>(await Send(second, "profile", login.Token)));
    }

    [Fact]
    public async Task UnknownAndWrongCredentialsFailAlikeAndSecretsAreNotStoredInPlainText()
    {
        using var server = Provider();
        using var client = Client(server);
        var session = await Success<Session>(await SignIn(client));
        await Error(await SignIn(client, "login", "Missing"), 401, "invalid_credentials");
        await Error(await SignIn(client, "login", password: _password + " "), 401, "invalid_credentials");
        var response = await Send(client, "profile", session.Token);
        var json = await response.Content.ReadAsStringAsync(Cancellation);
        Assert.DoesNotContain(_password, json);
        Assert.DoesNotContain(session.Token, json);
        foreach (var file in _root.GetFiles())
        {
            var contents = await File.ReadAllTextAsync(file.FullName, Cancellation);
            Assert.DoesNotContain(_password, contents);
            Assert.DoesNotContain(session.Token, contents);
        }
    }

    [Fact]
    public async Task TokenIsBoundToOneProviderAndExpiresAtTheAdvertisedTime()
    {
        using var server = Provider();
        using var client = Client(server);
        var session = await Success<Session>(await SignIn(client));
        using var otherServer = Provider(path: Path.Combine(_root.FullName, "other.sqlite"));
        using var other = Client(otherServer);
        await Error(await Send(other, "profile", session.Token), 401, "session_expired");
        _clock.Now = session.ExpiresAt.AddSeconds(-1);
        Assert.Equal(session.Account, await Success<Account>(await Send(client, "profile", session.Token)));
        _clock.Now = session.ExpiresAt;
        await Error(await Send(client, "profile", session.Token), 401, "session_expired");
        await Error(await Send(client, "update", session.Token, "Changed"), 401, "session_expired");
        await Error(await Send(client, "logout", session.Token), 401, "session_expired");
        var renewed = await Success<Session>(await SignIn(client, "login"));
        Assert.Equal(session.Account, renewed.Account);
    }

    [Fact]
    public async Task RejectsMalformedRequestsAndInsecureTransport()
    {
        using var server = Provider();
        using var http = server.CreateClient();
        await Error(await SignIn(http), 403, "https_required");
        using var client = Client(server);
        await Error(await SignIn(client, username: "invalid name"), 400, "invalid_username");
        await Error(await SignIn(client, password: new string('a', 14)), 400, "invalid_password");
        await Error(await SignIn(client, password: new string('a', 129)), 400, "invalid_password");
        await Error(await Send(client, "profile", null), 401, "session_expired");
        await Error(await Send(client, "profile", "malformed"), 401, "session_expired");
        var session = await Success<Session>(await SignIn(client));
        await Error(await Send(client, "update", session.Token, "  "), 400, "invalid_display_name");
        await Error(await Send(client, "update", session.Token, "a\nb"), 400, "invalid_display_name");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Authorization",
            new[] { "Bearer " + session.Token, "Bearer " + session.Token });
        await Error(await Send(client, "profile", null), 401, "session_expired");
    }

    [Theory]
    [InlineData("{", "application/json")]
    [InlineData("{}", "application/json; charset=bogus")]
    [InlineData("{}", "text/plain")]
    public async Task InvalidJsonReturnsAProblem(string json, string contentType)
    {
        using var server = Provider();
        using var client = Client(server);
        using var content = new StringContent(json);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        await Error(await client.PostAsync("/user/login", content, Cancellation), 400, "invalid_json");
    }

    [Fact]
    public async Task RegistrationAndLoginShareAnAttemptLimit()
    {
        using var server = Provider();
        using var client = Client(server);
        for (var i = 0; i < 10; i++)
        {
            await Error(await SignIn(client, "login", username: ""), 400, "invalid_username");
        }
        await Error(await SignIn(client), 429, "rate_limited");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/provider/info", Cancellation)).StatusCode);
    }
}
