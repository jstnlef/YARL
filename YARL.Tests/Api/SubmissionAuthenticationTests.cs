using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using YARL.Accounts;
using YARL.Api;
using YARL.Provider;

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

    [Fact]
    public void PreservesSoloAndAllThirtyTwoBandPositions()
    {
        using var server = Provider();
        var accounts = server.Services.GetRequiredService<AccountStore>();
        var auth = server.Services.GetRequiredService<SubmissionAuthentication>();
        var alice = accounts.Register("Alice", Guid.NewGuid().ToString())!;
        var bob = accounts.Register("Bob", Guid.NewGuid().ToString())!;
        var solo = auth.Check(Claims(alice));
        Assert.Equal(alice.Account.AccountId, Assert.Single(Assert.IsType<AuthenticatedRoster>(solo.Value).Accounts));

        var band = new Session?[32];
        band[1] = bob;
        band[31] = alice;
        var result = auth.Check(Claims(band));
        var identity = Assert.IsType<AuthenticatedRoster>(result.Value);
        Assert.Equal(band.Select(s => s?.Account.AccountId), identity.Accounts);
        Assert.Equal(ClaimError.InvalidForm, auth.Check(Claims([.. band, null])).Value);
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

        Assert.Equal(ClaimError.InvalidClaims, auth.Check(Claims(null, null)).Value);
        Assert.Equal(ClaimError.InvalidClaims, auth.Check(Claims(alice, null, anotherLogin)).Value);
        Assert.Equal(ClaimError.InvalidClaims, auth.Check(Claims(alice, wrongAccount)).Value);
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
        Assert.IsType<AuthenticatedRoster>(auth.Check(claims).Value);
        Assert.Equal(alice.ExpiresAt, clock.Now);
        Assert.Equal([2], Assert.IsType<ExpiredSessions>(auth.Check(claims).Value).Slots);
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
        Assert.Equal(ClaimError.InvalidClaims, auth.Check(Claims(alice, null)).Value);
    }

    [Fact]
    public void FailedSessionsIdentifyOnlyTheAffectedSlots()
    {
        using var server = Provider();
        var accounts = server.Services.GetRequiredService<AccountStore>();
        var auth = server.Services.GetRequiredService<SubmissionAuthentication>();
        var alice = accounts.Register("Alice", Guid.NewGuid().ToString())!;
        var bob = accounts.Register("Bob", Guid.NewGuid().ToString())!;
        var carol = accounts.Register("Carol", Guid.NewGuid().ToString())!;
        Assert.True(accounts.Logout(bob.Token));
        Assert.True(accounts.Logout(carol.Token));
        var result = auth.Check(Claims(alice, null, bob, carol));
        Assert.Equal([2, 3], Assert.IsType<ExpiredSessions>(result.Value).Slots);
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
            Assert.Equal(ClaimError.InvalidForm, auth.Check(Encoding.UTF8.GetBytes(input)).Value);
        }
    }
}
