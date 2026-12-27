using YARG.Core;
using YARG.Core.Audio;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Vocals;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.Replays;
using YARG.Core.Replays.Analyzer;
using YARL.Verification;

namespace YARL.Tests.Verification;

public sealed class VocalCoverageTests
{
    [Theory]
    [InlineData(VocalChartSelection.Solo, 1, false)]
    [InlineData(VocalChartSelection.Solo, 1, true)]
    [InlineData(VocalChartSelection.Harmonies, 1)]
    [InlineData(VocalChartSelection.Harmonies, 2)]
    [InlineData(VocalChartSelection.Harm1, 1)]
    [InlineData(VocalChartSelection.Harm2, 1)]
    [InlineData(VocalChartSelection.Harm3, 1)]
    public void CurrentVocalsReplayAcrossRatesAndUseExpertReference(VocalChartSelection selection, int microphones,
        bool voiceActivation = true)
    {
        var chart = new SongChart(480);
        chart.SyncTrack.Tempos.Add(new TempoChange(120, 0, 0));
        chart.SyncTrack.TimeSignatures.Add(new TimeSignatureChange(4, 4, 0, 0, 0, 0, 0, 0));
        chart.Vocals.Parts.Add(Part(false, 0));
        chart.Harmony.Parts.Add(Part(true, 0));
        chart.Harmony.Parts.Add(Part(true, 1));
        chart.Harmony.Parts.Add(Part(true, 2));
        var session = new VocalSessionDefinition(selection, selection, microphones);
        var profile = new YargProfile
        {
            CurrentInstrument = Instrument.PartyVocals, GameMode = GameMode.Vocals,
            CurrentDifficulty = Difficulty.Expert, EnginePreset = EnginePreset.Default.Id
        };
        var parameters = EnginePreset.Default.Vocals.Create([.05f,.11f,.19f,.46f,.77f,1.06f],
            [.05f,.1f,.2f,.35f,.65f,.95f], Difficulty.Expert, MicDevice.UPDATES_PER_SECOND,
            voiceActivation, microphones, session.SourceInstrument);
        float pitch = 60 + 4 * (selection.GetHarmonyPartIndex() ?? 0);
        var inputs = Enumerable.Range(1, 59).Select(t =>
            new GameInput(t / 60d, PartyVocalsInput.Pack(0, VocalsAction.Pitch), pitch)).ToArray();
        var engine = Play();
        var live = engine.EngineStats;
        var frame = VocalReplayFrameWriter.Create(profile, (VocalsEngineParameters) engine.BaseParameters, live, inputs, session);
        var data = new ReplayData(new(), new(), new(), true, [frame], []);
        var info = new ReplayInfo("", "", ReplayIO.REPLAY_VERSIONS.CURRENT, ReplayIO.ENGINE_VERSION,
            default, "", "", "", default, default, 1, 3, live.TotalScore, default, [], false,
            [live.ConstructReplayStats("Player", false)]);
        Assert.True(live.TotalScore > 0);
        foreach (int rate in new[] { 30, 60, 120, 144 })
        {
            var result = ReplayAnalyzer.AnalyzeReplay(chart, info, data, rate).Single();
            Assert.True(result.Passed, result.StatLog);
            Assert.Equal(live.TotalScore, result.ResultStats.TotalScore);
        }
        var analyzer = new ReplayAnalyzer(chart, info, data);
        var slot = Assert.IsType<VocalReplaySlot>(Assert.Single(analyzer.Slots));
        Assert.Equal(selection, slot.Session.EffectiveSelection);
        Assert.Equal(microphones, slot.Session.MicCount);
        var policy = RankedEligibility.Evaluate(analyzer);
        Assert.True(policy.Passes, string.Join(", ", policy.Reasons));
        Assert.Equal(new ExpertScore(2000), ExpertBandReference.Calculate(analyzer).Value);
        Assert.False(frame.Profile.IsBot);

        info.Stats[0] = live.ConstructReplayStats("Player", true);
        var assisted = RankedEligibility.Evaluate(new ReplayAnalyzer(chart, info, data));
        Assert.Equal(EligibilityStatus.Ineligible, assisted.Decision);
        Assert.Contains(EligibilityReason.ReplayPlayer, assisted.Reasons);

        VocalsEngine Play()
        {
            var vocal = VocalEngineFactory.Create(chart, profile, session, parameters, VocalEngineConsumer.Gameplay);
            var manager = new EngineManager();
            var engine = vocal.Engine;
            manager.Register(engine, vocal.RegistrationTrack, vocal.RegistrationIndex, chart, RockMeterPreset.Normal);
            engine.SetSpeed(1);
            manager.InitializeHappiness(true);
            foreach (var input in inputs)
            {
                var copy = input;
                engine.QueueInput(ref copy);
            }
            for (var i = -60; i <= 180; i++) manager.UpdateEngines(i / 60d);
            return engine;
        }

        static VocalsPart Part(bool harmony, int index)
        {
            var phrase = new VocalNote(NoteFlags.None, false, 0, 2, 0, 1920);
            phrase.AddChildNote(new VocalNote(60 + 4 * index, index, VocalNoteType.Lyric, 0, 1, 0, 960));
            return new VocalsPart(harmony, [new VocalsPhrase(0, 2, 0, 1920, phrase, new())], new(), new(), new(), new());
        }
    }
}
