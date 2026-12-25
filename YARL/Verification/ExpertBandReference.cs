using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Drums;
using YARG.Core.Engine.Drums.Engines;
using YARG.Core.Engine.Guitar;
using YARG.Core.Engine.Guitar.Engines;
using YARG.Core.Engine.Keys;
using YARG.Core.Engine.Keys.Engines;
using YARG.Core.Engine.Vocals;
using YARG.Core.Game;
using YARG.Core.Replays.Analyzer;

namespace YARL.Verification;

internal union ExpertReference(ExpertScore, ReferenceFailure, NotApplicable);
internal readonly record struct ExpertScore(long Value);
internal readonly record struct NotApplicable;

internal enum ReferenceFailure
{
    MissingExpertDifficulty,
    EmptyPart,
    UnsupportedMode,
    BotMissed,
    InvalidStats,
    CalculationFailed
}

internal static class ExpertBandReference
{
    public static ExpertReference Calculate(ReplayAnalyzer analyzer)
    {
        var chart = analyzer.Chart;
        var manager = new EngineManager();
        // Canonicalize only the reference. Keep duplicate slots and the recorded result order.
        foreach (var slot in analyzer.Slots.OrderBy(s => s.Instrument).ThenBy(s => s.Mode)
                     .ThenBy(s => (s as VocalReplaySlot)?.Session.EffectiveSelection))
        {
            var bot = slot.CloneProfile();
            bot.CurrentDifficulty = Difficulty.Expert;
            bot.IsBot = true;
            bot.LeftyFlip = false;

            if (slot is VocalReplaySlot vocals)
            {
                var session = ExpertSession(chart, vocals.Session);
                if (RankedEligibility.DefaultParameters(bot, session) is not VocalsEngineParameters parameters)
                {
                    return ReferenceFailure.UnsupportedMode;
                }
                var vocal = VocalEngineFactory.Create(chart, bot, session, parameters, VocalEngineConsumer.Analyzer);
                manager.Register(vocal.Engine, vocal.RegistrationTrack, vocal.RegistrationIndex,
                    chart, RockMeterPreset.Normal);
                continue;
            }

            var failure = ReferenceFailure.UnsupportedMode;
            switch (slot, RankedEligibility.DefaultParameters(bot))
            {
                case (InstrumentReplaySlot<DrumNote> drums, DrumsEngineParameters parameters)
                    when ExpertPart(drums, out failure) is { } notes:
                {
                    notes.SetDrumActivationFlags(StarPowerActivationType.RightmostNote);
                    manager.Register(new YargDrumsEngine(notes, chart.SyncTrack, parameters, true, slot.Mode == GameMode.EliteDrums),
                        notes, chart, RockMeterPreset.Normal);
                    break;
                }
                case (InstrumentReplaySlot<ProKeysNote> keys, KeysEngineParameters parameters)
                    when ExpertPart(keys, out failure) is { } notes:
                {
                    manager.Register(new YargProKeysEngine(notes, chart.SyncTrack, parameters, true),
                        notes, chart, RockMeterPreset.Normal);
                    break;
                }
                case (InstrumentReplaySlot<GuitarNote> guitar, GuitarEngineParameters parameters)
                    when ExpertPart(guitar, out failure) is { } notes:
                {
                    GuitarEngine engine = slot.Mode == GameMode.SixFretGuitar
                        ? new YargSixFretGuitarEngine(notes, chart.SyncTrack, parameters, true)
                        : new YargFiveFretGuitarEngine(notes, chart.SyncTrack, parameters, true);
                    manager.Register(engine, notes, chart, RockMeterPreset.Normal);
                    break;
                }
                case (InstrumentReplaySlot<GuitarNote> keys, KeysEngineParameters parameters)
                    when ExpertPart(keys, out failure) is { } notes:
                {
                    manager.Register(new YargFiveLaneKeysEngine(notes, chart.SyncTrack, parameters, true),
                        notes, chart, RockMeterPreset.Normal);
                    break;
                }
                default:
                    return failure;
            }
        }

        foreach (var slot in manager.Engines)
        {
            slot.BaseEngine.SetSpeed(1);
        }
        manager.InitializeHappiness(true);
        const int fps = 60;
        var end = chart.GetEndTime() + 3;
        for (var frame = -fps; frame <= end * fps; frame++)
        {
            manager.UpdateEngines((double)frame / fps);
        }

        long total = 0;
        foreach (var slot in manager.Engines)
        {
            var stats = slot.BaseEngine.BaseStats;
            if (CheckStats(stats) is { } failure)
            {
                return failure;
            }
            total += (long)stats.TotalScore + stats.BandBonusScore;
        }
        return total > 0 ? new ExpertScore(total) : ReferenceFailure.InvalidStats;
    }

    internal static ReferenceFailure? CheckStats(BaseStats stats)
    {
        // A negative miss count means the engine counted more hits than the chart contains.
        if (stats.NotesMissed < 0 || stats.NotesHit < 0 || stats.TotalNotes <= 0)
        {
            return ReferenceFailure.InvalidStats;
        }
        return stats.NotesMissed > 0 ? ReferenceFailure.BotMissed : null;
    }

    private static InstrumentDifficulty<T>? ExpertPart<T>(InstrumentReplaySlot<T> slot,
        out ReferenceFailure failure) where T : Note<T>
    {
        var part = slot.GetPart(Difficulty.Expert, leftyFlip: false);
        failure = part is null ? ReferenceFailure.MissingExpertDifficulty : ReferenceFailure.EmptyPart;
        return part is { Notes.Count: > 0 } ? part.Clone() : null;
    }

    private static VocalSessionDefinition ExpertSession(SongChart chart, VocalSessionDefinition recorded)
    {
        // Bot mic i targets part i, so a one-mic HARM3 performance still needs three reference slots.
        var parts = chart.GetVocalsTrack(recorded.SourceInstrument).Parts;
        int microphones = 1;
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i].NotePhrases.Count > 0)
            {
                microphones = i + 1;
            }
        }
        return new VocalSessionDefinition(recorded.EffectiveSelection, recorded.EffectiveSelection, microphones);
    }
}
