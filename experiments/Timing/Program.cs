using Melanchall.DryWetMidi.Core;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Guitar.Engines;
using YARG.Core.Game;
using YARG.Core.Input;

bool consistent = true;
var schedules = args.Contains("--split-only") ? new[] { true } : new[] { false, true };
foreach (var (activation, hit) in new[] { (1.012, 1.004), (1.004, 1.012) })
foreach (bool split in schedules)
foreach (bool reverse in new[] { false, true })
foreach (int fps in new[] { 60, 120 })
{
    var chart = new SongChart(480);
    chart.SyncTrack.Tempos.Add(new TempoChange(120, 0, 0));
    chart.SyncTrack.TimeSignatures.Add(new TimeSignatureChange(4, 4, 0, 0, 0, 0, 0, 0));
    var manager = new EngineManager();
    YargFiveFretGuitarEngine Register(bool bass)
    {
        double time = bass ? hit : 2;
        var note = new GuitarNote(FiveFretGuitarFret.Green, GuitarNoteType.Strum, GuitarNoteFlags.None,
            NoteFlags.None, time, 0, (uint)Math.Round(time * 960), 0);
        var track = new InstrumentDifficulty<GuitarNote>(bass ? Instrument.FiveFretBass : Instrument.FiveFretGuitar,
            Difficulty.Expert, new(new[] { note }), new(), new());
        var parameters = EnginePreset.Default.FiveFretGuitar.Create([.06f,.12f,.2f,.47f,.78f,1.15f],
            [.05f,.1f,.2f,.35f,.65f,.95f], bass);
        var engine = new YargFiveFretGuitarEngine(track, chart.SyncTrack, parameters, false);
        engine.SetSpeed(1);
        manager.Register(engine, track, chart, RockMeterPreset.Normal);
        return engine;
    }

    var first = Register(reverse);
    var second = Register(!reverse);
    var guitar = reverse ? second : first;
    var bass = reverse ? first : second;
    manager.InitializeHappiness(true);
    guitar.AwardUnisonBonus();
    guitar.AwardUnisonBonus();
    var inputs = new[] {
        (bass, GameInput.Create(.95, GuitarAction.Fret1, true)),
        (bass, GameInput.Create(hit, GuitarAction.StrumDown, true)),
        (guitar, GameInput.Create(activation, GuitarAction.StarPower, true)),
        (guitar, GameInput.Create(1.95, GuitarAction.Fret1, true)),
        (guitar, GameInput.Create(2.0, GuitarAction.StrumDown, true))
    }.OrderBy(x => x.Item2.Time).ToArray();
    int next = 0;
    var times = Enumerable.Range(0, 3 * fps + 1).Select(i => (double)i / fps);
    if (split) times = times.Union(inputs.Select(x => x.Item2.Time)).Order();
    foreach (double time in times)
    {
        while (next < inputs.Length && inputs[next].Item2.Time <= time)
        {
            var (player, input) = inputs[next++];
            player.QueueInput(ref input);
        }
        manager.UpdateEngines(time);
    }
    if (bass.BaseStats.NotesHit != 1 || guitar.BaseStats.NotesHit != 1 || guitar.StarPowerActivationTime != activation)
        throw new Exception($"Invalid fixture {bass.BaseStats.NotesHit} {guitar.BaseStats.NotesHit} {guitar.StarPowerActivationTime}");
    var bonus = bass.BaseStats.BandBonusScore;
    bool ok = bonus == (activation < hit ? bass.BaseStats.TotalScore : 0);
    consistent &= ok;
    Console.WriteLine($"SP={activation} hit={hit} split={split} bassFirst={reverse} Hz={fps} bass={bass.BaseStats.TotalScore} bonus={bonus} {(ok ? "OK" : "FAIL")}");
}
if (args.FirstOrDefault(a => a != "--split-only") is {} path) TraceBots(path);
return consistent ? 0 : 1;

static void TraceBots(string path)
{
    var chart = SongChart.FromMidi(in ParseSettings.Default_Midi, MidiFile.Read(path));
    foreach (bool power in new[] { true, false })
    foreach (bool reverse in new[] { false, true })
    foreach (int fps in new[] { 60, 120 })
    {
        var manager = new EngineManager();
        foreach (bool bass in new[] { reverse, !reverse })
        {
            var notes = (bass ? chart.FiveFretBass : chart.FiveFretGuitar).GetDifficulty(Difficulty.Expert).Clone();
            var parameters = EnginePreset.Default.FiveFretGuitar.Create(
                bass ? [.05f,.1f,.19f,.47f,.78f,1.15f] : [.06f,.12f,.2f,.47f,.78f,1.15f],
                [.05f,.1f,.2f,.35f,.65f,.95f], bass);
            var engine = new YargFiveFretGuitarEngine(notes, chart.SyncTrack, parameters, true);
            manager.Register(engine, notes, chart, RockMeterPreset.Normal);
            engine.SetSpeed(1);
            engine.AllowStarPower(power);
        }
        manager.InitializeHappiness(true);
        var end = chart.GetEndTime() + 3;
        for (int frame = -fps; frame <= end * fps; frame++)
            manager.UpdateEngines((double)frame / fps);
        var stats = manager.Engines.Select(x => x.BaseEngine.BaseStats).ToList();
        Console.WriteLine($"bots SP={power} bassFirst={reverse} Hz={fps} total={stats.Sum(s => s.TotalScore + s.BandBonusScore)} " +
            $"bonus={stats.Sum(s => s.BandBonusScore)} sustain={stats.Sum(s => s.SustainScore)} " +
            $"personalSP={stats.Sum(s => s.StarPowerScore)} activations={stats.Sum(s => s.StarPowerActivationCount)}");
    }
}
