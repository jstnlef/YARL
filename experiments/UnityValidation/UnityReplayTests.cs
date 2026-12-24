using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using NUnit.Framework;
using UnityEngine;
using YARG.Core;
using YARG.Core.Engine;
using YARG.Core.Engine.Guitar.Engines;
using YARG.Core.Game;
using YARG.Core.Input;
using YARG.Core.Replays;
using YARG.Core.Replays.Analyzer;
using YARG.Core.Song.Cache;
using static YARG.Tests.EditMode.ProductionObjects;

namespace YARG.Tests.EditMode
{
    public sealed class UnityReplayTests
    {
        [TestCase("solo", 1, 60, 0, 0)]
        [TestCase("band", 2, 120, 0, 0)]
        [TestCase("paused", 2, 30, 0, 1)]
        [TestCase("calibrated", 2, 30, 25, 0)]
        [TestCase("calibrated-expired", 2, 30, 25, 0)]
        [TestCase("mixed-calibration", 2, 60, 25, 0)]
        [TestCase("excessive-pauses", 2, 60, 0, 4)]
        [TestCase("mixed-expired", 2, 60, 25, 0)]
        public void SaveGameplayReplay(string scenario, int count, int fps, int offsetMs, int pauses)
        {
            var mixed = scenario.StartsWith("mixed-", StringComparison.Ordinal);
            var root = Environment.GetEnvironmentVariable("YARL_UNITY_OUTPUT");
            var folder = Directory.CreateDirectory(Path.Combine(root, scenario)).FullName;
            var song = CacheHandler.RunScan(false, Path.Combine(folder, "cache.bin"),
                Path.Combine(folder, "bad.txt"), false, new List<string> { Path.Combine(root, "song") })
                .Entries.Single().Value.Single();
            var chart = song.LoadChart();
            using var settings = new TemporarySettings();
            SetSetting(settings.Current, "NoFail", "On");
            var host = new GameObject("Replay verification");
            host.SetActive(false);
            Component Add(string type)
            {
                var child = new GameObject(type);
                child.SetActive(false);
                child.transform.SetParent(host.transform);
                return child.AddComponent(Find(type));
            }

            var players = (IList) Activator.CreateInstance(typeof(List<>).MakeGenericType(Find("YARG.Gameplay.Player.BasePlayer")));
            try
            {
                var manager = Add("YARG.Gameplay.GameManager");
                var engines = new EngineManager();
                var runner = FormatterServices.GetUninitializedObject(Find("YARG.Playback.SongRunner"));
                GC.SuppressFinalize(runner);
                SetMember(runner, "Started", true);
                SetMember(runner, "SongSpeed", 1f);
                SetMember(manager, "_songRunner", runner);
                SetMember(manager, "Song", song);
                SetMember(manager, "EngineManager", engines);
                SetMember(manager, "_players", players);
                SetMember(manager, "_frameTimes", new List<double>());
                var records = (List<PauseInfo>) GetMember(manager, "PauseInfo");
                for (int i = 0; i < pauses; i++)
                    records.Add(new PauseInfo { PauseTime = .5 + i, PauseLength = 2 });

                for (int i = 0; i < count; i++)
                {
                    var profile = new YargProfile
                    {
                        Name = "Guest " + i, CurrentInstrument = Instrument.FiveFretGuitar,
                        CurrentDifficulty = Difficulty.Expert, EnginePreset = EnginePreset.Default.Id,
                        InputCalibrationMilliseconds = mixed && i == 1 ? 0 : offsetMs
                    };
                    var person = FormatterServices.GetUninitializedObject(Find("YARG.Player.YargPlayer"));
                    SetMember(person, "Profile", profile);
                    SetMember(person, "IsActive", true);
                    SetMember(person, "ColorProfile", ColorProfile.Default);
                    SetMember(person, "CameraPreset", CameraPreset.Default);
                    SetMember(person, "RockMeterPreset", RockMeterPreset.Normal);

                    var track = chart.FiveFretGuitar.GetDifficulty(Difficulty.Expert).Clone();
                    var param = EnginePreset.Default.FiveFretGuitar.Create(
                        new[] {.06f,.12f,.2f,.47f,.78f,1.15f}, new[] {.05f,.1f,.2f,.35f,.65f,.95f}, false);
                    var engine = new YargFiveFretGuitarEngine(track, chart.SyncTrack, param, false);
                    engine.SetSpeed(1);
                    var slot = engines.Register(engine, track, chart, RockMeterPreset.Normal, -profile.InputCalibrationSeconds);
                    var player = Add("YARG.Gameplay.Player.FiveFretGuitarPlayer");
                    SetMember(player, "GameManager", manager);
                    SetMember(player, "Player", person);
                    SetMember(player, "TrackView", Add("YARG.Gameplay.HUD.TrackView"));
                    SetMember(player, "Engine", engine);
                    SetMember(player, "EngineContainer", slot);
                    SetMember(player, "EngineParams", param);
                    SetMember(player, "_replayInputs", new List<GameInput>());
                    players.Add(player);
                }

                engines.InitializeHappiness(true);
                var inputs = new[]
                {
                    GameInput.Create(.95, GuitarAction.Fret1, true),
                    GameInput.Create(1, GuitarAction.StrumDown, true),
                    GameInput.Create(1.05, GuitarAction.StrumDown, false),
                    GameInput.Create(2, GuitarAction.StrumDown, true),
                    GameInput.Create(2.05, GuitarAction.StrumDown, false),
                    GameInput.Create(mixed ? 2.99 : 2.25, GuitarAction.StarPower, true),
                    GameInput.Create(3, GuitarAction.StrumDown, true)
                };
                int duration = scenario.EndsWith("-expired", StringComparison.Ordinal) ? 16 : 5;
                int next = 0;
                for (int tick = -fps; tick <= duration * fps; tick++)
                {
                    double time = (double) tick / fps;
                    while (next < inputs.Length && inputs[next].Time <= time)
                    {
                        foreach (var player in players) Call(player, "OnGameInput", inputs[next]);
                        next++;
                    }
                    Call(manager, "AwardUnisonBonuses", time);
                    foreach (var player in players) Call(player, "UpdateEngine", time);
                }

                var scores = players.Cast<object>().Select(p => (int) GetMember(p, "Score")).ToArray();
                var bonuses = players.Cast<object>().Select(p => (int) GetMember(p, "BandBonusScore")).ToArray();
                Assert.That(scores.Sum() + bonuses.Sum(), Is.EqualTo(count == 1 ? 200 : 600));
                var replay = (ReplayInfo) Call(manager, "SaveReplay", (double) duration, folder);
                Assert.That(replay, Is.Not.Null);
                Assert.That(replay.BandScore, Is.EqualTo(scores.Sum()));
                File.WriteAllLines(Path.Combine(folder, "live.csv"), scores.Select((s, i) => $"{s},{bonuses[i]}"));
                Call(Find("YARG.Replays.ReplayContainer"), "RemoveReplay", replay.FilePath);

                // Analyze the saved file as-is, without restoring any live state.
                var (status, info, data) = ReplayIO.TryDeserialize(replay.FilePath, default);
                Assert.That(status, Is.EqualTo(ReplayReadResult.Valid));
                Assert.That(info.ReplayVersion, Is.EqualTo(22));
                for (int i = 0; i < count; i++)
                {
                    var person = GetMember(players[i], "Player");
                    var live = (YargProfile) GetMember(person, "Profile");
                    Assert.That(data.Frames[i].Profile.InputCalibrationMilliseconds, Is.EqualTo(live.InputCalibrationMilliseconds));
                }
                foreach (int rate in new[] { 30, 60, 120, 144 })
                {
                    var results = ReplayAnalyzer.AnalyzeReplay(song.LoadChart(), info, data, rate);
                    Assert.That(results.Length, Is.EqualTo(count));
                    for (int i = 0; i < count; i++)
                    {
                        Assert.That(results[i].Passed, Is.True, results[i].StatLog);
                        Assert.That(results[i].ResultStats.TotalScore, Is.EqualTo(scores[i]));
                        Assert.That(results[i].ResultStats.BandBonusScore, Is.EqualTo(bonuses[i]));
                    }
                }
            }
            finally
            {
                foreach (var player in players) SetMember(player, "GameManager", null);
                UnityEngine.Object.DestroyImmediate(host);
            }
        }
    }
}
