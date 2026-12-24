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
using YARG.Core.Replays;

namespace YARL.Leaderboards.Services;

internal static class ExpertBandReference
{
    public static long? Calculate(SongChart chart, ReplayInfo info, ReplayFrame[] frames)
    {
        var manager = new EngineManager();
        // Keep duplicate parts and ignore player order and the difficulties actually played.
        foreach (var frame in frames.OrderBy(f => f.Profile.CurrentInstrument).ThenBy(f => f.Profile.GameMode))
        {
            var profile = frame.Profile;
            if (profile.GameMode == GameMode.Vocals)
            {
                var recorded = VocalReplaySessionResolver.Resolve(chart, info, frame);
                // Match VocalsPlayer.GetLiveMicrophoneCount for bots. Mic i targets part i,
                // so a one-mic HARM3 performance still needs three reference slots.
                var parts = chart.GetVocalsTrack(recorded.SourceInstrument).Parts;
                int slots = 1;
                for (int i = 0; i < parts.Count; i++)
                    if (parts[i].NotePhrases.Count > 0) slots = i + 1;
                var session = new VocalSessionDefinition(recorded.EffectiveSelection, recorded.EffectiveSelection, slots);
                var bot = profile.CloneForPlayback();
                bot.CurrentDifficulty = Difficulty.Expert;
                bot.IsBot = true;
                if (RankedEligibility.DefaultParameters(bot, session) is not VocalsEngineParameters vocals)
                    return null;
                var vocal = VocalEngineFactory.Create(chart, bot, session, vocals, VocalEngineConsumer.Analyzer);
                manager.Register(vocal.Engine, vocal.RegistrationTrack, vocal.RegistrationIndex,
                    chart, RockMeterPreset.Normal);
                continue;
            }
            var parameters = RankedEligibility.DefaultParameters(profile);
            if (parameters is null) return null;
            if (parameters is DrumsEngineParameters drums)
            {
                if (!chart.GetDrumsTrack(profile.CurrentInstrument).TryGetDifficulty(Difficulty.Expert, out var track) || track.Notes.Count == 0)
                    return null;
                var notes = track.Clone();
                notes.SetDrumActivationFlags(StarPowerActivationType.RightmostNote);
                manager.Register(new YargDrumsEngine(notes, chart.SyncTrack, drums, true, profile.GameMode == GameMode.EliteDrums),
                    notes, chart, RockMeterPreset.Normal);
            }
            else if (profile.CurrentInstrument == Instrument.ProKeys && parameters is KeysEngineParameters proKeys)
            {
                if (!chart.ProKeys.TryGetDifficulty(Difficulty.Expert, out var track) || track.Notes.Count == 0)
                    return null;
                var notes = track.Clone();
                manager.Register(new YargProKeysEngine(notes, chart.SyncTrack, proKeys, true),
                    notes, chart, RockMeterPreset.Normal);
            }
            else if (profile.GameMode == GameMode.SixFretGuitar && parameters is GuitarEngineParameters six)
            {
                var instrument = profile.CurrentInstrument;
                var part = instrument.IsSixFret() ? chart.GetSixFretTrack(instrument) : chart.GetFiveFretTrack(instrument);
                if (!part.TryGetDifficulty(Difficulty.Expert, out var track) || track.Notes.Count == 0)
                    return null;
                // Always use the standard orientation for a lineup's reference.
                var notes = chart.GetSixFretPlayableDifficulty(instrument, Difficulty.Expert).Clone();
                manager.Register(new YargSixFretGuitarEngine(notes, chart.SyncTrack, six, true),
                    notes, chart, RockMeterPreset.Normal);
            }
            else
            {
                var part = chart.GetFiveFretTrack(profile.CurrentInstrument);
                if (!part.TryGetDifficulty(Difficulty.Expert, out var track) || track.Notes.Count == 0)
                    return null;
                var notes = track.Clone();
                if (parameters is GuitarEngineParameters guitar)
                    manager.Register(new YargFiveFretGuitarEngine(notes, chart.SyncTrack, guitar, true),
                        notes, chart, RockMeterPreset.Normal);
                else if (parameters is KeysEngineParameters keys)
                    manager.Register(new YargFiveLaneKeysEngine(notes, chart.SyncTrack, keys, true),
                        notes, chart, RockMeterPreset.Normal);
                else return null;
            }
        }

        foreach (var slot in manager.Engines) slot.BaseEngine.SetSpeed(1);
        manager.InitializeHappiness(true);
        const int fps = 60;
        var end = chart.GetEndTime() + 3;
        for (var frame = -fps; frame <= end * fps; frame++)
            manager.UpdateEngines((double)frame / fps);

        long total = 0;
        foreach (var slot in manager.Engines)
        {
            var stats = slot.BaseEngine.BaseStats;
            if (stats.NotesMissed != 0 || stats.NotesHit == 0) return null;
            total += (long)stats.TotalScore + stats.BandBonusScore;
        }
        return total > 0 ? total : null;
    }
}
