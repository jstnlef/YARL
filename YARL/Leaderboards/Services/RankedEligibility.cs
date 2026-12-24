using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Drums;
using YARG.Core.Engine.Vocals;
using YARG.Core.Game;
using YARG.Core.Replays;

namespace YARL.Leaderboards.Services;

// Only evaluates claims observable in a standard replay. Account attribution is separate.
internal sealed class RankedEligibility
{
    public const string Ruleset = "official-default-v1";
    private readonly HashSet<string> _violations = [];
    private readonly HashSet<string> _unknowns = [];

    public bool Passes => _violations.Count == 0 && _unknowns.Count == 0;
    public string Decision => _violations.Count > 0 ? "ineligible" : Passes ? "eligible" : "indeterminate";
    public IEnumerable<string> Reasons => _violations.Concat(_unknowns);
    public void Reject(string reason) => _violations.Add(reason);
    public void Unresolved(string reason) => _unknowns.Add(reason);

    public static RankedEligibility Evaluate(SongChart chart, ReplayInfo info, ReplayData data)
    {
        var policy = new RankedEligibility();
        if (info.SongSpeed != 1) policy.Reject("nonstandard_speed");

        // Match GameManager.CheckForRewindInvalidation: a one-second rewind per pause,
        // at most three seconds within an inclusive 20-second window of song time.
        var start = 0;
        for (var i = 0; i < info.Pauses.Length; i++)
        {
            var time = info.Pauses[i].PauseTime;
            while (info.Pauses[start].PauseTime < time - 20) start++;
            if (i - start + 1 > 3) policy.Reject("excessive_pauses");
        }

        for (var i = 0; i < data.PlayerCount; i++)
        {
            var frame = data.Frames[i];
            var profile = frame.Profile;
            if (profile.CurrentModifiers != 0) policy.Reject("modifiers");
            if (profile.IsBot) policy.Reject("bot");
            if (info.Stats[i].IsReplayPlayer) policy.Reject("replay_player");
            if (profile.EnginePreset != EnginePreset.Default.Id) policy.Reject("nondefault_preset");
            if (data.GetRockMeterPreset(profile.RockMeterPreset) is not null)
                policy.Unresolved("custom_rock_meter");

            if (frame.EngineParameters.SongSpeed != 1)
            {
                policy.Reject("nonstandard_speed");
                continue;
            }
            var session = profile.GameMode is GameMode.Vocals or GameMode.PartyVocals
                ? VocalReplaySessionResolver.Resolve(chart, info, frame)
                : null;
            var matches = MatchesDefault(frame, session);
            if (matches is null)
            {
                policy.Unresolved("parameters_unchecked");
                continue;
            }
            if (!matches.Value) policy.Reject("nondefault_parameters");

            var difficulty = profile.CurrentDifficulty;
            var instrument = profile.CurrentInstrument;
            var (count, end) = profile.GameMode switch
            {
                GameMode.Vocals when session != null => VocalBounds(chart, session, profile),
                GameMode.FourLaneDrums or GameMode.FiveLaneDrums or GameMode.EliteDrums =>
                    PartBounds(chart.GetDrumsTrack(instrument).GetDifficulty(difficulty)),
                GameMode.SixFretGuitar =>
                    PartBounds(chart.GetSixFretPlayableDifficulty(instrument, difficulty, profile.LeftyFlip)),
                GameMode.ProKeys when instrument == Instrument.ProKeys =>
                    PartBounds(chart.ProKeys.GetDifficulty(difficulty)),
                _ => PartBounds(chart.GetFiveFretTrack(instrument).GetDifficulty(difficulty))
            };
            if (count == 0) policy.Reject("empty_part");
            if (info.ReplayLength < end) policy.Reject("incomplete_part");
        }
        return policy;
    }

    private static (int, double) PartBounds<T>(InstrumentDifficulty<T> part) where T : Note<T> =>
        (part.Notes.Count, part.GetLastNoteEndTime());

    private static (int, double) VocalBounds(SongChart chart, VocalSessionDefinition session, YargProfile profile)
    {
        if (!VocalChartSelector.TryResolve(chart, session.EffectiveSelection, out var selected) ||
            selected != session.EffectiveSelection) return (0, 0);
        var parts = VocalChartSelector.PrepareParts(chart, selected, profile);
        return (parts.Sum(p => p.NotePhrases.Count), parts.Max(p => p.GetLastNoteEndTime()));
    }

    // These are the Unity track thresholds, including five-lane keys on guitar and bass.
    internal static BaseEngineParameters? DefaultParameters(YargProfile profile, VocalSessionDefinition? session = null)
    {
        float[] solo = [.05f, .1f, .2f, .35f, .65f, .95f];
        var instrument = profile.CurrentInstrument;
        if (profile.GameMode == GameMode.Vocals && instrument == Instrument.PartyVocals &&
            session is not null)
            return EnginePreset.Default.Vocals.Create([.05f, .11f, .19f, .46f, .77f, 1.06f], solo,
                profile.CurrentDifficulty, MicDevice.UPDATES_PER_SECOND, true, session.MicCount, session.SourceInstrument);

        if (!profile.HasValidInstrument) return null;
        if (profile.GameMode is GameMode.FourLaneDrums or GameMode.FiveLaneDrums or GameMode.EliteDrums)
        {
            var mode = instrument switch
            {
                Instrument.FourLaneDrums => DrumsEngineParameters.DrumMode.NonProFourLane,
                Instrument.ProDrums => DrumsEngineParameters.DrumMode.ProFourLane,
                Instrument.FiveLaneDrums => DrumsEngineParameters.DrumMode.FiveLane,
                _ => (DrumsEngineParameters.DrumMode?)null
            };
            return mode.HasValue ? EnginePreset.Default.Drums.Create(
                [.06f, .12f, .2f, .45f, .75f, 1.09f], solo, mode.Value) : null;
        }

        var bass = instrument is Instrument.FiveFretBass or Instrument.SixFretBass;
        float[] stars = bass ? [.05f, .1f, .19f, .47f, .78f, 1.15f] : [.06f, .12f, .2f, .47f, .78f, 1.15f];
        return profile.GameMode switch
        {
            GameMode.FiveFretGuitar => EnginePreset.Default.FiveFretGuitar.Create(stars, solo, bass),
            GameMode.SixFretGuitar => EnginePreset.Default.SixFretGuitar.Create(stars, solo, bass),
            GameMode.ProKeys => EnginePreset.Default.ProKeys.Create(stars, solo, bass),
            _ => null
        };
    }

    private static bool? MatchesDefault(ReplayFrame frame, VocalSessionDefinition? session)
    {
        var expected = DefaultParameters(frame.Profile, session);
        if (expected is null) return null;
        expected.SongSpeed = expected.HitWindow.Scale = 1;
        return Serialize(expected).AsSpan().SequenceEqual(Serialize(frame.EngineParameters));
    }

    private static byte[] Serialize(BaseEngineParameters parameters)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        parameters.Serialize(writer);
        return stream.ToArray();
    }
}
