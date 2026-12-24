using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Drums;
using YARG.Core.Engine.Guitar;
using YARG.Core.Engine.Keys;
using YARG.Core.Game;
using YARG.Core.Replays;
using YARL.Leaderboards.Services;

namespace YARL.Tests.Leaderboards.Services;

public sealed class InstrumentCoverageTests
{
    public static TheoryData<GameMode, Instrument> Parts()
    {
        var cases = new TheoryData<GameMode, Instrument>();
        foreach (var mode in new[] { GameMode.FiveFretGuitar, GameMode.SixFretGuitar, GameMode.ProKeys,
                     GameMode.FourLaneDrums, GameMode.FiveLaneDrums, GameMode.EliteDrums })
        foreach (var instrument in mode.PossibleInstruments())
            if (instrument != Instrument.EliteDrums) cases.Add(mode, instrument);
        return cases;
    }

    [Theory]
    [MemberData(nameof(Parts))]
    public void RequiresCompleteSelectedPartAndUsesItsExpertTrack(GameMode mode, Instrument instrument)
    {
        var chart = new SongChart(480);
        chart.SyncTrack.Tempos.Add(new TempoChange(120, 0, 0));
        chart.SyncTrack.TimeSignatures.Add(new TimeSignatureChange(4, 4, 0, 0, 0, 0, 0, 0));
        var profile = new YargProfile
        {
            GameMode = mode, CurrentInstrument = instrument, CurrentDifficulty = Difficulty.Hard,
            EnginePreset = EnginePreset.Default.Id
        };
        var parameters = RankedEligibility.DefaultParameters(profile);
        Assert.NotNull(parameters);
        parameters.SongSpeed = parameters.HitWindow.Scale = 1;
        BaseStats stats = parameters switch
        {
            DrumsEngineParameters => new DrumsStats(),
            KeysEngineParameters => new KeysStats(),
            _ => new GuitarStats()
        };
        var frame = new ReplayFrame(profile, parameters, stats, []);
        var data = new ReplayData(new(), new(), new(), true, [frame], []);
        ReplayInfo Info(double length) => new("", "", ReplayIO.REPLAY_VERSIONS.CURRENT, ReplayIO.ENGINE_VERSION,
            default, "", "", "", default, default, 1, length, 0, default, [], false,
            [stats.ConstructReplayStats("Player", false)]);

        AddPart(Difficulty.Hard);
        Assert.Contains("incomplete_part", RankedEligibility.Evaluate(chart, Info(.9), data).Reasons);
        Assert.True(RankedEligibility.Evaluate(chart, Info(3), data).Passes);
        Assert.Null(ExpertBandReference.Calculate(chart, Info(3), [frame, frame]));
        AddPart(Difficulty.Expert);
        var score = ExpertBandReference.Calculate(chart, Info(3), [frame, frame]);
        Assert.True(score > 0);
        Assert.Equal(score, ExpertBandReference.Calculate(chart, Info(3), [frame, frame]));
        parameters.StarMultiplierThresholds[0] = 2;
        Assert.Contains("nondefault_parameters", RankedEligibility.Evaluate(chart, Info(3), data).Reasons);

        void AddPart(Difficulty difficulty)
        {
            void Add<T>(InstrumentTrack<T> track, T note) where T : Note<T>
            {
                var part = new InstrumentDifficulty<T>(instrument, difficulty);
                part.Notes.Add(note);
                track.AddDifficulty(difficulty, part);
            }

            if (instrument == Instrument.ProKeys)
                Add(chart.ProKeys, new ProKeysNote(1, 0, 0, 1, 0, 960, 0));
            else if (parameters is DrumsEngineParameters)
                Add(chart.GetDrumsTrack(instrument), new DrumNote(FourLaneDrumPad.RedDrum, 0, 0, 0, 1, 960));
            else if (instrument.IsSixFret())
                Add(chart.GetSixFretTrack(instrument), new GuitarNote(SixFretGuitarFret.Black1, 0, 0, 0, 1, 0, 960, 0));
            else
                Add(chart.GetFiveFretTrack(instrument), new GuitarNote(FiveFretGuitarFret.Green, 0, 0, 0, 1, 0, 960, 0));
        }
    }

    [Theory]
    [InlineData(GameMode.EliteDrums, Instrument.EliteDrums)]
    [InlineData(GameMode.FiveLaneDrums, Instrument.ProDrums)]
    [InlineData(GameMode.ProKeys, Instrument.SixLaneKeys)]
    [InlineData(GameMode.ProGuitar, Instrument.ProGuitar_17Fret)]
    public void UnhandledPartsHaveNoRankedDefaults(GameMode mode, Instrument instrument) =>
        Assert.Null(RankedEligibility.DefaultParameters(new YargProfile { GameMode = mode, CurrentInstrument = instrument }));
}
