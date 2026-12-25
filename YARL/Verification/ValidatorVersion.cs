using System.Reflection;
using YARG.Core.Replays;

namespace YARL.Verification;

internal sealed record ValidatorVersion(
    string Ruleset,
    int ReplayVersion,
    int EngineVersion,
    string? Build,
    string? CoreBuild)
{
    public static ValidatorVersion ForCurrentBuild()
    {
        // ReplayIO accepts the current pair. A Core upgrade needs a deliberate compatibility decision.
        var pair = (Replay: ReplayIO.REPLAY_VERSIONS.CURRENT, Engine: ReplayIO.ENGINE_VERSION);
        if (pair != (22, 10))
        {
            throw new InvalidOperationException(
                $"Review the official ruleset before enabling Core replay/engine versions {pair}.");
        }

        return new("official-default-v1", pair.Replay, pair.Engine,
            BuildOf(typeof(ReplayVerifier).Assembly), BuildOf(typeof(ReplayIO).Assembly));
    }

    private static string? BuildOf(Assembly assembly) =>
        assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
}
