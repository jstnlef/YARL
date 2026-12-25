using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using YARL.Accounts;
using YARL.Api;
using YARL.Provider;
using YARL.Standings;

namespace YARL.Tests.Api;

public sealed class SubmissionAuthenticationTests(TestApiFactory factory) : IClassFixture<TestApiFactory>, IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();

    public void Dispose() => _root.Delete(true);

    private WebApplicationFactory<Program> Provider(bool band = true) =>
        factory.WithWebHostBuilder(builder =>
        {
            const string flags = ProviderMetadataOptions.SectionName + ":Capabilities:";
            builder.UseSetting("Leaderboards:StandingsDatabase", Path.Combine(_root.FullName, "provider.sqlite"));
            builder.UseSetting(flags + "SupportsAccounts", "true");
            builder.UseSetting(flags + "SupportsBand", band.ToString());
        });

    internal static byte[] Claims(params Session?[] participants) =>
        JsonSerializer.SerializeToUtf8Bytes(participants.Select(s =>
            s == null ? null : new { accountId = s.Account.AccountId, token = s.Token }));

    internal static ProblemHttpResult Problem(AuthenticationResult result, int status, string code)
    {
        var problem = Assert.IsType<ProblemHttpResult>(result.Value);
        Assert.Equal(status, problem.StatusCode);
        Assert.Equal(code, problem.ProblemDetails.Extensions["code"]);
        Assert.Equal(false, problem.ProblemDetails.Extensions["retryable"]);
        return problem;
    }

    [Fact]
    public void PreservesSoloAndAllThirtyTwoBandPositions()
    {
        using var server = Provider();
        var accounts = server.Services.GetRequiredService<AccountStore>();
        var auth = server.Services.GetRequiredService<SubmissionAuthentication>();
        var alice = accounts.Register("Alice", Guid.NewGuid().ToString())!;
        var bob = accounts.Register("Bob", Guid.NewGuid().ToString())!;
        var solo = auth.Check(Guid.NewGuid(), "solo", [1], Claims(alice));
        Assert.Equal(alice.Account.AccountId, Assert.Single(Assert.IsType<SubmissionIdentity>(solo.Value).Accounts));

        var band = new Session?[32];
        band[1] = bob;
        band[31] = alice;
        var result = auth.Check(Guid.NewGuid(), "band", [1], Claims(band));
        var identity = Assert.IsType<SubmissionIdentity>(result.Value);
        Assert.Equal(band.Select(s => s?.Account.AccountId), identity.Accounts);
        Problem(auth.Check(Guid.NewGuid(), "band", [1], Claims([.. band, null])), 400, "invalid_form");
    }

    [Fact]
    public void RejectsAllGuestsDuplicateAccountsAndSwappedTokens()
    {
        using var server = Provider();
        var accounts = server.Services.GetRequiredService<AccountStore>();
        var auth = server.Services.GetRequiredService<SubmissionAuthentication>();
        var password = Guid.NewGuid().ToString();
        var alice = accounts.Register("Alice", password)!;
        var anotherLogin = accounts.Login("Alice", password)!;
        var bob = accounts.Register("Bob", password)!;
        var wrongAccount = new Session(alice.Token, alice.ExpiresAt, bob.Account);

        Problem(auth.Check(Guid.NewGuid(), "test", [1], Claims(null, null)), 403, "invalid_claims");
        Problem(auth.Check(Guid.NewGuid(), "test", [1], Claims(alice, null, anotherLogin)), 403, "invalid_claims");
        Problem(auth.Check(Guid.NewGuid(), "test", [1], Claims(alice, wrongAccount)), 403, "invalid_claims");
    }

    [Fact]
    public void ExpiryUsesOneCutoffForTheWholeBand()
    {
        using var original = Provider();
        var clock = new Clock();
        using var server = original.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddSingleton<TimeProvider>(clock)));
        var accounts = server.Services.GetRequiredService<AccountStore>();
        var auth = server.Services.GetRequiredService<SubmissionAuthentication>();
        var alice = accounts.Register("Alice", Guid.NewGuid().ToString())!;
        var bob = accounts.Register("Bob", Guid.NewGuid().ToString())!;
        var claims = Claims(bob, null, alice);

        clock.Now = alice.ExpiresAt.AddSeconds(-1);
        Assert.IsType<SubmissionIdentity>(auth.Check(Guid.NewGuid(), "test", [1], claims).Value);
        Assert.Equal(alice.ExpiresAt, clock.Now);
        Problem(auth.Check(Guid.NewGuid(), "test", [1], claims), 401, "session_expired");
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow()
        {
            var now = Now;
            Now = now.AddSeconds(1);
            return now;
        }
    }

    [Fact]
    public void BandCapabilityCountsGuestSlots()
    {
        using var server = Provider(band: false);
        var accounts = server.Services.GetRequiredService<AccountStore>();
        var auth = server.Services.GetRequiredService<SubmissionAuthentication>();
        var alice = accounts.Register("Alice", Guid.NewGuid().ToString())!;
        Problem(auth.Check(Guid.NewGuid(), "test", [1], Claims(alice, null)), 403, "invalid_claims");
    }

    [Fact]
    public async Task FailedSessionsIdentifyOnlyTheAffectedSlots()
    {
        using var server = Provider();
        var accounts = server.Services.GetRequiredService<AccountStore>();
        var auth = server.Services.GetRequiredService<SubmissionAuthentication>();
        var alice = accounts.Register("Alice", Guid.NewGuid().ToString())!;
        var bob = accounts.Register("Bob", Guid.NewGuid().ToString())!;
        var carol = accounts.Register("Carol", Guid.NewGuid().ToString())!;
        Assert.True(accounts.Logout(bob.Token));
        Assert.True(accounts.Logout(carol.Token));
        var result = auth.Check(Guid.NewGuid(), "test", [1], Claims(alice, null, bob, carol));
        var problem = Problem(result, 401, "session_expired");

        var http = new DefaultHttpContext { RequestServices = server.Services };
        using var body = new MemoryStream();
        http.Response.Body = body;
        await ((IResult) problem).ExecuteAsync(http);
        Assert.Equal(401, http.Response.StatusCode);
        var json = Encoding.UTF8.GetString(body.ToArray());
        foreach (var login in new[] { alice, bob, carol })
        {
            Assert.DoesNotContain(login.Token, json);
            Assert.DoesNotContain(login.Account.AccountId, json);
        }
        using var document = JsonDocument.Parse(json);
        var errors = document.RootElement.GetProperty("errors");
        Assert.Equal(2, errors.EnumerateObject().Count());
        Assert.Equal("session_expired", errors.GetProperty("participants[2].token")[0].GetString());
        Assert.Equal("session_expired", errors.GetProperty("participants[3].token")[0].GetString());
    }

    [Fact]
    public void MalformedClaimsCannotBecomeGuestSlots()
    {
        using var server = Provider();
        var auth = server.Services.GetRequiredService<SubmissionAuthentication>();
        string[] malformed =
        [
            "", "{", "null", "[]", "[{}]", "[false]", """[{"accountId":"a"}]""",
            """[{"accountId":null,"token":"t"}]""", """[{"accountId":"a","token":null}]""",
            """[{"accountId":"a","token":"t","token":"u"}]""",
            """[{"accountId":"a","token":"t","guest":true}]""",
            new string(' ', 16384) + "[null]"
        ];
        foreach (var input in malformed)
        {
            Problem(auth.Check(Guid.NewGuid(), "test", [1], Encoding.UTF8.GetBytes(input)), 400, "invalid_form");
        }
    }
}
