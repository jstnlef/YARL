using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging.Abstractions;
using YARL.Catalog;

namespace YARL.Verification;

// A disposable process bounds the impact of a bad recording. It never receives a session or database handle.
internal sealed class VerificationWorker(SongCatalog catalog, ValidatorVersion validator,
    ILogger<VerificationWorker> logger) : IDisposable
{
    private readonly SemaphoreSlim _capacity = new(2);
    internal TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(30);
    internal long MemoryLimit { get; init; } = 512L * 1024 * 1024;
    internal const int HeapLimitExitCode = 71;
    internal string Executable { get; init; } =
        Path.Combine(AppContext.BaseDirectory, OperatingSystem.IsWindows() ? "YARL.exe" : "YARL");

    public void Dispose() => _capacity.Dispose();

    public async Task<VerificationOutcome> Verify(string path, int players, CancellationToken token)
    {
        if (!await _capacity.WaitAsync(0, token))
        {
            return VerificationFailure.WorkerBusy;
        }

        try
        {
            using var process = Process.Start(StartInfo(path, players))!;
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
            deadline.CancelAfter(Timeout);
            var lifetime = Supervise(process, deadline);
            var reply = Exchange(process, players, deadline.Token);
            try
            {
                await Task.WhenAll(lifetime, reply);
            }
            catch (Exception ex) when (ex is IOException or OperationCanceledException &&
                lifetime.IsCompletedSuccessfully && (deadline.IsCancellationRequested || process.ExitCode == HeapLimitExitCode))
            {
                // Stopping the worker can also close a pending pipe read.
            }

            token.ThrowIfCancellationRequested();
            if (deadline.IsCancellationRequested || process.ExitCode == HeapLimitExitCode)
            {
                return VerificationFailure.WorkerLimit;
            }
            return process.ExitCode == 0 ? await reply : VerificationFailure.WorkerFailed;
        }
        catch (Exception ex) when (ex is IOException or JsonException or Win32Exception or InvalidOperationException)
        {
            logger.LogWarning("Ranked verification worker failed ({Error})", ex.GetType().Name);
            return VerificationFailure.WorkerFailed;
        }
        finally
        {
            _capacity.Release();
        }
    }

    // Keep supervision independent of pipe I/O. A blocked read may need the child to exit first.
    private async Task Supervise(Process process, CancellationTokenSource deadline)
    {
        var exit = process.WaitForExitAsync(CancellationToken.None);
        try
        {
            while (!exit.IsCompleted && !deadline.IsCancellationRequested)
            {
                process.Refresh();
                if (process.WorkingSet64 > MemoryLimit)
                {
                    deadline.Cancel();
                    break;
                }
                await Task.WhenAny(exit, Task.Delay(100, deadline.Token));
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception && process.HasExited)
        {
            // The worker exited during the memory sample.
        }
        finally
        {
            if (!exit.IsCompleted)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (Exception ex) when (ex is InvalidOperationException or Win32Exception && process.HasExited)
                {
                    // The worker finished between the last sample and the kill.
                }
            }
            await exit;
        }
    }

    private ProcessStartInfo StartInfo(string path, int players)
    {
        var info = new ProcessStartInfo(Executable)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            WorkingDirectory = Path.GetDirectoryName(path)!
        };
        info.ArgumentList.Add("verify-ranked");
        info.ArgumentList.Add(path);
        info.ArgumentList.Add(players.ToString(CultureInfo.InvariantCulture));
        info.Environment.Clear();
        foreach (var name in new[] { "DOTNET_ROOT", "SystemRoot", "TMPDIR", "TEMP", "TMP" })
        {
            if (Environment.GetEnvironmentVariable(name) is { } value)
            {
                info.Environment[name] = value;
            }
        }
        info.Environment["DOTNET_GCHeapHardLimit"] = "10000000"; // 256 MiB
        return info;
    }

    // The worker asks for exactly one chart after decoding. Never rescan or reactivate the release per upload.
    private async Task<VerificationOutcome> Exchange(Process process, int players, CancellationToken token)
    {
        var input = process.StandardOutput.BaseStream;
        var frame = await ReadFrame(input, token);
        SongHash hash = default;
        ReleaseChart? source = null;
        if (frame.Length == 40 && SongHash.TryParse(Encoding.ASCII.GetString(frame), out hash))
        {
            source = catalog.Find(hash)?.Source;
            var chart = source == null ? "null" : JsonSerializer.Serialize(source, WorkerJson.Default.ReleaseChart);
            await process.StandardInput.WriteLineAsync(chart.AsMemory(), token);
            process.StandardInput.Close();
            frame = await ReadFrame(input, token);
        }
        var reply = JsonSerializer.Deserialize(frame, WorkerJson.Default.WorkerReply);
        if (reply?.Invalid is { } invalid)
        {
            return invalid;
        }
        if (reply?.Failure is { } failure)
        {
            return failure;
        }
        if (reply?.Assessment is not { } result || source == null || result.SongHash != hash ||
            result.CatalogManifestSha256 != source.ManifestSha256 || result.Validator != validator ||
            result.Players.Length != players)
        {
            return VerificationFailure.WorkerFailed;
        }
        return result;
    }

    // Bound worker output before allocating a response buffer in the server.
    private static async Task<byte[]> ReadFrame(Stream input, CancellationToken token)
    {
        var header = new byte[4];
        await input.ReadExactlyAsync(header, token);
        var size = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (size is <= 0 or > 65536)
        {
            throw new IOException("Invalid verification response size.");
        }
        var bytes = new byte[size];
        await input.ReadExactlyAsync(bytes, token);
        return bytes;
    }

    private static void Send(Stream output, ReadOnlySpan<byte> bytes)
    {
        Span<byte> header = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
        output.Write(header);
        output.Write(bytes);
        output.Flush();
    }

    internal static void Run(string path, int players)
    {
        using var output = Console.OpenStandardOutput();
        Console.SetOut(TextWriter.Null);
        CatalogEntry? Resolve(SongHash hash)
        {
            Send(output, Encoding.ASCII.GetBytes(hash.Value));
            var source = JsonSerializer.Deserialize(Console.ReadLine()!, WorkerJson.Default.ReleaseChart);
            return source == null ? null : new CatalogEntry(new SongMetadata(hash, source.Chart.Title, ""),
                source.Load, source);
        }

        WorkerReply reply = ReplayVerifier.Verify(path, players, Resolve, ValidatorVersion.ForCurrentBuild(),
            NullLogger.Instance) switch
        {
            PerformanceAssessment result => new(Assessment: result),
            RejectionReason invalid => new(Invalid: invalid),
            VerificationFailure failure => new(Failure: failure)
        };
        Send(output, JsonSerializer.SerializeToUtf8Bytes(reply, WorkerJson.Default.WorkerReply));
    }
}

internal sealed record WorkerReply(PerformanceAssessment? Assessment = null, RejectionReason? Invalid = null,
    VerificationFailure? Failure = null);

[JsonSourceGenerationOptions(IgnoreReadOnlyProperties = true)]
[JsonSerializable(typeof(WorkerReply))]
[JsonSerializable(typeof(ReleaseChart))]
internal partial class WorkerJson : JsonSerializerContext;
