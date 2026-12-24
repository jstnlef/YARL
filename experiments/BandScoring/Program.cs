using System.Globalization;
using Melanchall.DryWetMidi.Core;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Drums;
using YARG.Core.Engine.Drums.Engines;
using YARG.Core.Engine.Guitar;
using YARG.Core.Engine.Guitar.Engines;
using YARG.Core.Game;
using YARG.Core.Song.Cache;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args.Length == 0)
    throw new ArgumentException("Pass a MIDI file or song folders.");
var fps = int.Parse(Environment.GetEnvironmentVariable("BAND_FPS") ?? "60");
if (fps <= 0) throw new ArgumentOutOfRangeException(nameof(fps));

bool stress = Environment.GetEnvironmentVariable("BAND_STRESS") == "1";
bool duplicates = Environment.GetEnvironmentVariable("BAND_DUPLICATES") == "1";
string[] lineups = duplicates
    ? ["G", "B", "D", "GG", "BB", "DD", "GB", "BG", "GD", "BD", "GGG", "BBB", "DDD",
       "GBD", "GGB", "GBB", "GGGG", "BBBB", "DDDD", "GGBB", "GGBD", "GBBD", "GBDD"]
    : ["GB", "GD", "BD", "GBD"];
if (stress)
{
    var mixed = new string('G', 11) + new string('B', 11) + new string('D', 10);
    lineups = Environment.GetEnvironmentVariable("BAND_SCALE") == "1"
        ? new[] { 4, 8, 16, 24, 28, 29, 30, 31, 32 }.Select(n => new string('G', n)).ToArray()
        : [new string('G', 32), new string('B', 32), new string('D', 32), mixed,
           new string(mixed.Reverse().ToArray())];
    Console.WriteLine("song,lineup,fps,score,bonus,misses,fiveStars,unisons,ms,allocatedBytes,fitsInt32,uncheckedScore");
}
else Console.WriteLine("song,lineup,scenario,score,bonus,misses,fiveStars,reference,C,D" +
    (duplicates ? ",unisons" : ""));
if (args.Length == 1 && File.Exists(args[0]))
{
    if (Path.GetExtension(args[0]).Equals(".chart", StringComparison.OrdinalIgnoreCase))
        Compare("fixture", SongChart.FromFile(in ParseSettings.Default_Chart, args[0]));
    else
        Compare("fixture", SongChart.FromMidi(in ParseSettings.Default_Midi, MidiFile.Read(args[0])));
    return;
}

var temp = Directory.CreateTempSubdirectory();
try
{
    var cache = CacheHandler.RunScan(false, Path.Combine(temp.FullName, "cache.bin"),
        Path.Combine(temp.FullName, "bad.txt"), false, args.ToList());
    Console.Error.WriteLine($"{cache.Entries.Count} unique charts");
    int limit = int.Parse(Environment.GetEnvironmentVariable("BAND_LIMIT") ?? int.MaxValue.ToString());
    foreach (var (hash, entries) in cache.Entries.OrderBy(x => x.Key.ToString(), StringComparer.Ordinal).Take(limit))
        if (entries[0].LoadChart() is {} chart)
            Compare(hash.ToString(), chart);
}
finally
{
    temp.Delete(true);
}

void Compare(string song, SongChart chart)
{
    var end = chart.GetEndTime() + 3;
    foreach (var lineup in lineups)
    {
        if (stress)
        {
            var start = System.Diagnostics.Stopwatch.StartNew();
            long initial = GC.GetAllocatedBytesForCurrentThread();
            var result = Run(Difficulty.Expert);
            double elapsed = start.Elapsed.TotalMilliseconds;
            long allocated = GC.GetAllocatedBytesForCurrentThread() - initial;
            if (result is null) continue;
            Console.WriteLine($"{song},{lineup},{fps},{result.Score},{result.Bonus},{result.Misses}," +
                $"{result.Cutoff},{result.Unisons},{elapsed:F2},{allocated}," +
                $"{result.Score is >= 0 and <= int.MaxValue},{unchecked((int) result.Score)}");
            continue;
        }

        var expert = Run(Difficulty.Expert);
        if (expert is null || expert.Score <= 0 || expert.Cutoff <= 0) continue;
        Write("Expert", expert);
        Write("Delayed", Run(Difficulty.Expert, delayed: true));
        Write("Hard", Run(Difficulty.Hard));
        if (duplicates)
        {
            Write("OneEasy", Run(Difficulty.Expert, firstEasy: true));
            Write("OneDelayed", Run(Difficulty.Expert, firstDelayed: true));
            continue;
        }
        Write("Medium", Run(Difficulty.Medium));
        Write("Easy", Run(Difficulty.Easy));
        if (lineup == "GBD") Write("EasyDrums", Run(Difficulty.Expert, easyDrums: true));

        void Write(string scenario, Result? run)
        {
            if (run is null) return;
            double c = 100.0 * run.Score / expert.Cutoff;
            double d = 100.0 * run.Score / expert.Score;
            Console.WriteLine($"{song},{lineup},{scenario},{run.Score},{run.Bonus},{run.Misses},{expert.Cutoff},{expert.Score},{c:F6},{d:F6}" +
                (duplicates ? $",{run.Unisons}" : ""));
        }

        Result? Run(Difficulty difficulty, bool delayed = false, bool easyDrums = false,
            bool firstEasy = false, bool firstDelayed = false)
        {
            var manager = new EngineManager();
            int unisons = 0;
            if (duplicates || stress) manager.OnUnisonPhraseSuccess += () => unisons++;
            float[] solo = [.05f, .1f, .2f, .35f, .65f, .95f];
            for (int i = 0; i < lineup.Length; i++)
            {
                char part = lineup[i];
                var level = firstEasy && i == 0 ? Difficulty.Easy : difficulty;
                if (part == 'D')
                {
                    if (!chart.FourLaneDrums.TryGetDifficulty(easyDrums ? Difficulty.Easy : level, out var drums)
                        || drums.Notes.Count == 0) return null;
                    var notes = drums.Clone();
                    notes.SetDrumActivationFlags(StarPowerActivationType.RightmostNote);
                    var parameters = EnginePreset.Default.Drums.Create([.06f,.12f,.2f,.45f,.75f,1.09f],
                        solo, DrumsEngineParameters.DrumMode.NonProFourLane);
                    manager.Register(new YargDrumsEngine(notes, chart.SyncTrack, parameters, true, false),
                        notes, chart, RockMeterPreset.Normal);
                }
                else
                {
                    bool bass = part == 'B';
                    var track = bass ? chart.FiveFretBass : chart.FiveFretGuitar;
                    if (!track.TryGetDifficulty(level, out var frets) || frets.Notes.Count == 0) return null;
                    var notes = frets.Clone();
                    var parameters = EnginePreset.Default.FiveFretGuitar.Create(
                        bass ? [.05f,.1f,.19f,.47f,.78f,1.15f] : [.06f,.12f,.2f,.47f,.78f,1.15f], solo, bass);
                    manager.Register(new ReferenceGuitar(notes, chart.SyncTrack, parameters, delayed || (firstDelayed && i == 0)),
                        notes, chart, RockMeterPreset.Normal);
                }
            }

            foreach (var slot in manager.Engines) slot.BaseEngine.SetSpeed(1);
            manager.InitializeHappiness(true);
            int cutoff = EngineManager.GetStarScoreCutoffs(manager.Engines)[4];
            for (int frame = -fps; frame <= end * fps; frame++)
                manager.UpdateEngines((double)frame / fps);
            var stats = manager.Engines.Select(x => x.BaseEngine.BaseStats).ToArray();
            long bonus = stats.Sum(x => (long) x.BandBonusScore);
            return new(stats.Sum(x => (long) x.TotalScore) + bonus, bonus, stats.Sum(x => x.NotesMissed), cutoff, unisons);
        }
    }
}

record Result(long Score, long Bonus, int Misses, int Cutoff, int Unisons);

class ReferenceGuitar(InstrumentDifficulty<GuitarNote> notes, SyncTrack sync, GuitarEngineParameters parameters,
    bool delayed) : YargFiveFretGuitarEngine(notes, sync, parameters, true)
{
    protected override void UpdateBot(double time)
    {
        base.UpdateBot(time);
        if (delayed && BaseStats.StarPowerTickAmount < TicksPerFullSpBar)
            IsStarPowerInputActive = false;
    }
}
