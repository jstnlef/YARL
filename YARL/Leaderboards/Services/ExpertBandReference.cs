using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Drums;
using YARG.Core.Engine.Drums.Engines;
using YARG.Core.Engine.Guitar;
using YARG.Core.Engine.Guitar.Engines;
using YARG.Core.Engine.Keys;
using YARG.Core.Engine.Keys.Engines;
using YARG.Core.Game;
using YARG.Core.Replays;

namespace YARL.Leaderboards.Services;

internal static class ExpertBandReference
{
    // These are the Unity track thresholds, including five-lane keys on guitar and bass.
    internal static BaseEngineParameters? DefaultParameters(YargProfile profile)
    {
        float[] solo = [.05f, .1f, .2f, .35f, .65f, .95f];
        if (profile.CurrentInstrument == Instrument.FourLaneDrums && profile.GameMode == GameMode.FourLaneDrums)
            return EnginePreset.Default.Drums.Create([.06f, .12f, .2f, .45f, .75f, 1.09f],
                solo, DrumsEngineParameters.DrumMode.NonProFourLane);

        if (profile.CurrentInstrument is not (Instrument.FiveFretGuitar or Instrument.FiveFretBass))
            return null;

        var bass = profile.CurrentInstrument == Instrument.FiveFretBass;
        float[] stars = bass ? [.05f, .1f, .19f, .47f, .78f, 1.15f] : [.06f, .12f, .2f, .47f, .78f, 1.15f];
        return profile.GameMode switch
        {
            GameMode.FiveFretGuitar => EnginePreset.Default.FiveFretGuitar.Create(stars, solo, bass),
            GameMode.ProKeys => EnginePreset.Default.ProKeys.Create(stars, solo, bass),
            _ => null
        };
    }

    public static long? Calculate(SongChart chart, ReplayFrame[] frames)
    {
        var manager = new EngineManager();
        // Keep duplicate parts and ignore player order and the difficulties actually played.
        foreach (var profile in frames.Select(f => f.Profile).OrderBy(p => p.CurrentInstrument).ThenBy(p => p.GameMode))
        {
            var parameters = DefaultParameters(profile);
            if (parameters is null) return null;
            if (parameters is DrumsEngineParameters drums)
            {
                if (!chart.FourLaneDrums.TryGetDifficulty(Difficulty.Expert, out var track) || track.Notes.Count == 0)
                    return null;
                var notes = track.Clone();
                notes.SetDrumActivationFlags(StarPowerActivationType.RightmostNote);
                manager.Register(new YargDrumsEngine(notes, chart.SyncTrack, drums, true, false),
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
