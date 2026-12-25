using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using YARL.Accounts;
using YARL.Catalog;
using YARL.Verification;
using static YARL.Tests.Api.SubmissionAuthenticationTests;

namespace YARL.Tests.Api;

public sealed partial class ReplayVerificationTests
{
    private static WebApplicationFactory<Program> WithStub(WebApplicationFactory<Program> server,
        int timeoutMs = 5000, long memoryLimit = 512L * 1024 * 1024, bool missing = false) =>
        server.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
            services.AddSingleton(sp => new VerificationWorker(sp.GetRequiredService<SongCatalog>(),
                sp.GetRequiredService<ValidatorVersion>(), sp.GetRequiredService<ILogger<VerificationWorker>>())
            {
                Timeout = TimeSpan.FromMilliseconds(timeoutMs),
                MemoryLimit = memoryLimit,
                Executable = Path.Combine(AppContext.BaseDirectory, missing ? "missing" :
                    OperatingSystem.IsWindows() ? "WorkerStub.exe" : "WorkerStub")
            })));

    [Theory]
    [InlineData("timeout", HttpStatusCode.UnprocessableEntity, "verification_limit")]
    [InlineData("memory", HttpStatusCode.UnprocessableEntity, "verification_limit")]
    [InlineData("heap", HttpStatusCode.UnprocessableEntity, "verification_limit")]
    [InlineData("crash", HttpStatusCode.InternalServerError, "verification_failed")]
    [InlineData("missing", HttpStatusCode.InternalServerError, "verification_failed")]
    public async Task WorkerFailureLeavesServiceAvailableAndKeyRetryable(string cause, HttpStatusCode status, string code)
    {
        var bytes = CreateReplay(CreateSong(), 1, false);
        using var server = RankedProvider();
        using var limited = WithStub(server, cause == "timeout" ? 1000 : 5000,
            cause == "memory" ? 1 : long.MaxValue, cause == "missing");
        using var client = limited.CreateClient();
        var session = limited.Services.GetRequiredService<AccountStore>().Register("Alice", Guid.NewGuid().ToString())!;
        var key = Guid.NewGuid();
        var marker = Path.Combine(_root.FullName, "started");
        var input = cause switch
        {
            "timeout" or "memory" => $"wait\n{marker}",
            "heap" => $"exit\n{VerificationWorker.HeapLimitExitCode}",
            _ => "exit\n1"
        };
        var response = await Submit(client, key, Encoding.UTF8.GetBytes(input), Claims(session))
            .WaitAsync(TimeSpan.FromSeconds(8), _token);
        await AssertProblem(response, status, code);
        if (cause == "timeout")
        {
            AssertExited(marker);
        }
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/provider/info", _token)).StatusCode);
        using var healthy = server.CreateClient();
        await Receipt(await Submit(healthy, key, bytes, Claims(session)), "credited");
    }

    private static void AssertExited(string marker)
    {
        var pid = int.Parse(File.ReadAllText(marker));
        try
        {
            using var child = Process.GetProcessById(pid);
            Assert.True(child.HasExited);
        }
        catch (ArgumentException)
        {
            // The OS already reaped the child.
        }
    }

    [Fact]
    public async Task FastWorkerExitsPreserveTheReplayRejection()
    {
        CreateSong();
        using var server = RankedProvider();
        var worker = server.Services.GetRequiredService<VerificationWorker>();
        var path = Path.Combine(_root.FullName, "invalid.replay");
        File.WriteAllBytes(path, [1]);
        for (var i = 0; i < 8; i++)
        {
            var outcome = await worker.Verify(path, 1, _token);
            Assert.Equal(RejectionReason.InvalidReplay, outcome.Value);
        }
    }

    [Fact]
    public async Task BusyWorkersReturn503AndCancellationReleasesBothSlots()
    {
        var bytes = CreateReplay(CreateSong(), 1, false);
        using var server = RankedProvider();
        using var limited = WithStub(server, timeoutMs: 12000);
        using var client = limited.CreateClient();
        var session = limited.Services.GetRequiredService<AccountStore>().Register("Alice", Guid.NewGuid().ToString())!;
        var worker = limited.Services.GetRequiredService<VerificationWorker>();
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(_token);
        var markers = new[] { Path.Combine(_root.FullName, "first"), Path.Combine(_root.FullName, "second") };
        var pending = markers.Select(marker =>
        {
            var path = marker + ".input";
            File.WriteAllText(path, $"wait\n{marker}");
            return worker.Verify(path, 1, cancel.Token);
        }).ToArray();

        try
        {
            using var startup = CancellationTokenSource.CreateLinkedTokenSource(_token);
            startup.CancelAfter(TimeSpan.FromSeconds(5));
            while (!markers.All(File.Exists))
            {
                await Task.Delay(10, startup.Token);
            }
            await AssertProblem(await Submit(client, Guid.NewGuid(), bytes, Claims(session)),
                HttpStatusCode.ServiceUnavailable, "provider_unavailable", retryable: true);
        }
        finally
        {
            cancel.Cancel();
            foreach (var task in pending)
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(5), _token));
            }
        }
        Assert.All(markers, AssertExited);
        var retries = markers.Select(marker =>
        {
            File.WriteAllText(marker, $"exit\n{VerificationWorker.HeapLimitExitCode}");
            return worker.Verify(marker, 1, _token);
        });
        Assert.All(await Task.WhenAll(retries), result => Assert.Equal(VerificationFailure.WorkerLimit, result.Value));
    }

    [Fact]
    public async Task OutOfRangeScoreDoesNotConsumeKey()
    {
        var bytes = CreateReplay(CreateSong(), 1, false);
        using var server = RankedProvider();
        using var healthy = server.CreateClient();
        var path = Path.Combine(_root.FullName, "original.replay");
        File.WriteAllBytes(path, bytes);
        var original = Verify(server, path);
        var overflow = original with { CalculatedPlayerTotal = (long) int.MaxValue + 1 };
        var json = JsonSerializer.Serialize(new WorkerReply(overflow), WorkerJson.Default.WorkerReply);
        var input = Encoding.UTF8.GetBytes($"reply\n{original.SongHash}\n{json}");
        using var limited = WithStub(server);
        using var client = limited.CreateClient();
        var session = server.Services.GetRequiredService<AccountStore>().Register("Alice", Guid.NewGuid().ToString())!;
        var key = Guid.NewGuid();
        await AssertProblem(await Submit(client, key, input, Claims(session)),
            HttpStatusCode.UnprocessableEntity, "score_out_of_range");
        await Receipt(await Submit(healthy, key, bytes, Claims(session)), "credited");
    }

    private sealed class PendingBody : MemoryStream
    {
        public TaskCompletionSource Reading { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            Reading.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return 0;
        }
    }

    [Fact]
    public async Task FifthConcurrentUploadIsRateLimitedBeforeReadingTheBody()
    {
        var bytes = CreateReplay(CreateSong(), 1, false);
        using var server = RankedProvider();
        using var client = server.CreateClient();
        var session = server.Services.GetRequiredService<AccountStore>().Register("Alice", Guid.NewGuid().ToString())!;
        var key = Guid.NewGuid();
        var bodies = Enumerable.Range(0, 4).Select(_ => new PendingBody()).ToArray();
        var uploads = bodies.Select(body => server.Server.SendAsync(context =>
        {
            context.Request.Method = "POST";
            context.Request.Path = "/submissions";
            context.Request.Headers["Idempotency-Key"] = Guid.NewGuid().ToString();
            context.Request.ContentType = "multipart/form-data; boundary=test";
            context.Request.Body = body;
        }, _token)).ToArray();

        try
        {
            await Task.WhenAll(bodies.Select(body => body.Reading.Task)).WaitAsync(TimeSpan.FromSeconds(5), _token);
            await AssertProblem(await Submit(client, key, bytes, Claims(session)),
                HttpStatusCode.TooManyRequests, "rate_limited", retryable: true);
        }
        finally
        {
            foreach (var body in bodies)
            {
                body.Release.TrySetResult();
            }
            await Task.WhenAll(uploads);
        }
        await Receipt(await Submit(client, key, bytes, Claims(session)), "credited");
    }
}
