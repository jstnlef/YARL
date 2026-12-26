using YARG.Core.Replays;

namespace YARL.Verification;

// The disposable worker receives only the path of this request's replay.
// Both files live in the same private directory for the lifetime of the request.
internal sealed class SubmissionFiles : IDisposable
{
    internal const int MaxRequestBytes = ReplayVerifier.MaxReplayBytes + ScoringChartIO.MaxBytes + 65536;
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory();
    public string ReplayPath => Path.Combine(_directory.FullName, "attempt.replay");
    public static string ChartPath(string replayPath) => Path.ChangeExtension(replayPath, ".scoring");
    public void Dispose() => _directory.Delete(recursive: true);
}
