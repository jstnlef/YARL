using YARG.Core.Chart;
using YARG.Core.Engine;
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
            while (info.Pauses[start].PauseTime < time - 20)
            {
                start++;
            }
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

    private static bool? MatchesDefault(YargProfile profile, ReplaySlot slot)
    {
        // Voice activation is an input preference independent of the scoring preset.
        var vocal = slot.Parameters as VocalsEngineParameters;
        var expected = EnginePreset.Default.CreateParameters(profile, (slot as VocalReplaySlot)?.Session,
            singToActivateStarPower: vocal?.SingToActivateStarPower ?? true);
        if (expected is null)
        {
            return null;
        }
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
