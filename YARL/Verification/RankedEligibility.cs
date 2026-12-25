using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Drums;
using YARG.Core.Engine.Vocals;
using YARG.Core.Game;
using YARG.Core.Replays.Analyzer;

namespace YARL.Verification;

internal enum EligibilityStatus
{
    Eligible,
    Ineligible,
    Indeterminate
}

internal enum EligibilityReason
{
    NonstandardSpeed,
    ExcessivePauses,
    Modifiers,
    Bot,
    ReplayPlayer,
    NondefaultPreset,
    CustomRockMeter,
    ParametersUnchecked,
    NondefaultParameters,
    EmptyPart,
    IncompletePart,
    ScoreOrStatsMismatch,
    ExpertReferenceUnavailable,
    SessionHistoryUnavailable,
    OwnershipUnverified
}

internal sealed record EligibilityDecision(EligibilityStatus Status, EligibilityReason[] Reasons);

// Only evaluates claims observable in a standard replay. Account attribution is separate.
internal sealed class RankedEligibility
{
    public const string Ruleset = "official-default-v1";
    private readonly HashSet<EligibilityReason> _violations = [];
    private readonly HashSet<EligibilityReason> _unknowns = [];

    public bool Passes => _violations.Count == 0 && _unknowns.Count == 0;
    public EligibilityStatus Decision => _violations.Count > 0 ? EligibilityStatus.Ineligible
        : Passes ? EligibilityStatus.Eligible : EligibilityStatus.Indeterminate;
    public IEnumerable<EligibilityReason> Reasons => _violations.Concat(_unknowns);
    public void Reject(EligibilityReason reason) => _violations.Add(reason);
    public void Unresolved(EligibilityReason reason) => _unknowns.Add(reason);

    public static RankedEligibility Evaluate(ReplayAnalyzer analyzer)
    {
        var info = analyzer.Info;
        var policy = new RankedEligibility();
        if (info.SongSpeed != 1)
        {
            policy.Reject(EligibilityReason.NonstandardSpeed);
        }

        // Match GameManager.CheckForRewindInvalidation: a one-second rewind per pause,
        // at most three seconds within an inclusive 20-second window of song time.
        var start = 0;
        for (var i = 0; i < info.Pauses.Length; i++)
        {
            var time = info.Pauses[i].PauseTime;
            while (info.Pauses[start].PauseTime < time - 20) start++;
            if (i - start + 1 > 3)
            {
                policy.Reject(EligibilityReason.ExcessivePauses);
            }
        }

        for (var i = 0; i < analyzer.Slots.Count; i++)
        {
            var slot = analyzer.Slots[i];
            var profile = slot.CloneProfile();
            if (profile.CurrentModifiers != 0)
            {
                policy.Reject(EligibilityReason.Modifiers);
            }
            if (profile.IsBot)
            {
                policy.Reject(EligibilityReason.Bot);
            }
            if (info.Stats[i].IsReplayPlayer)
            {
                policy.Reject(EligibilityReason.ReplayPlayer);
            }
            if (profile.EnginePreset != EnginePreset.Default.Id)
            {
                policy.Reject(EligibilityReason.NondefaultPreset);
            }
            if (slot.CustomRockMeter != null)
            {
                policy.Unresolved(EligibilityReason.CustomRockMeter);
            }

            if (slot.Parameters.SongSpeed != 1)
            {
                policy.Reject(EligibilityReason.NonstandardSpeed);
                continue;
            }
            var matches = MatchesDefault(profile, slot);
            if (matches is null)
            {
                policy.Unresolved(EligibilityReason.ParametersUnchecked);
                continue;
            }
            if (!matches.Value)
            {
                policy.Reject(EligibilityReason.NondefaultParameters);
            }

            var (count, end) = slot switch
            {
                VocalReplaySlot vocals => (vocals.Parts.Sum(p => p.NotePhrases.Count),
                    vocals.Parts.Max(p => p.GetLastNoteEndTime())),
                InstrumentReplaySlot<DrumNote> drums => PartBounds(drums.PlayedPart),
                InstrumentReplaySlot<ProKeysNote> keys => PartBounds(keys.PlayedPart),
                InstrumentReplaySlot<GuitarNote> guitar => PartBounds(guitar.PlayedPart),
                _ => throw new InvalidOperationException("Unknown replay slot.")
            };
            if (count == 0)
            {
                policy.Reject(EligibilityReason.EmptyPart);
            }
            if (info.ReplayLength < end)
            {
                policy.Reject(EligibilityReason.IncompletePart);
            }
        }
        return policy;
    }

    private static (int, double) PartBounds<T>(InstrumentDifficulty<T> part) where T : Note<T> =>
        (part.Notes.Count, part.GetLastNoteEndTime());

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

    private static bool? MatchesDefault(YargProfile profile, ReplaySlot slot)
    {
        var expected = DefaultParameters(profile, (slot as VocalReplaySlot)?.Session);
        if (expected is null) return null;
        expected.SongSpeed = expected.HitWindow.Scale = 1;
        return Serialize(expected).AsSpan().SequenceEqual(Serialize(slot.Parameters));
    }

    private static byte[] Serialize(BaseEngineParameters parameters)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        parameters.Serialize(writer);
        return stream.ToArray();
    }
}
