using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using NUnit.Framework;
using UnityEngine;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Engine.Keys;
using YARG.Core.Engine.Keys.Engines;
using YARG.Core.Engine.Vocals;
using YARG.Core.Engine;
using YARG.Core.Engine.Drums;
using YARG.Core.Engine.Drums.Engines;
using YARG.Core.Engine.Guitar;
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
        [TestCase("instruments", 3, 60, 0, 0)]
        [TestCase("solo", 1, 60, 0, 0)]
        [TestCase("band", 2, 120, 0, 0)]
        [TestCase("paused", 2, 30, 0, 1)]
        [TestCase("calibrated", 2, 30, 25, 0)]
        [TestCase("calibrated-expired", 2, 30, 25, 0)]
        [TestCase("mixed-calibration", 2, 60, 25, 0)]
        [TestCase("excessive-pauses", 2, 60, 0, 4)]
        [TestCase("mixed-expired", 2, 60, 25, 0)]
        [TestCase("keys", 1, 30, 0, 0)]
        [TestCase("keys-miss", 1, 60, 0, 0)]
        [TestCase("pro-keys", 1, 144, 0, 0)]
        [TestCase("vocals", 1, 60, 0, 0)]
        [TestCase("censored-vocals", 1, 60, 0, 0)]
        [TestCase("censored-band", 2, 60, 0, 0)]
        [TestCase("harmonies", 1, 60, 0, 0)]
        [TestCase("harm2", 1, 60, 0, 0)]
        [TestCase("ensemble", 3, 120, 0, 0)]
        [TestCase("ensemble-expert", 3, 60, 0, 0)]
        public void SaveGameplayReplay(string scenario, int count, int fps, int offsetMs, int pauses)
        {
            Record(scenario, count, fps, offsetMs, pauses);
        }

        internal static void Record(string scenario, int count, int fps, int offsetMs, int pauses,
            string output = null, Action<Component, object> beforePlay = null, Action<Component, ReplayInfo> afterSave = null)
        {
            var mixed = scenario.StartsWith("mixed-", StringComparison.Ordinal);
            bool censored = scenario.StartsWith("censored-", StringComparison.Ordinal);
            var parts = scenario switch
            {
                "ensemble" or "ensemble-expert" => new[] { "keys", "pro-keys", "harmonies" },
                "censored-band" => new[] { "pro-keys", "vocals" },
                "censored-vocals" => new[] { "vocals" },
                _ => Enumerable.Repeat(scenario == "keys-miss" ? "keys" : scenario, count).ToArray()
            };
            bool extended = parts[0] is "keys" or "pro-keys" or "vocals" or "harmonies" or "harm2";
            var root = Environment.GetEnvironmentVariable("YARL_UNITY_OUTPUT");
            var folder = Directory.CreateDirectory(output ?? Path.Combine(root, scenario)).FullName;
            var song = CacheHandler.RunScan(false, Path.Combine(folder, "cache.bin"),
                Path.Combine(folder, "bad.txt"), false, new List<string> { Path.Combine(root, "charts", extended ? "extended" : "song") })
                .Entries.Single().Value.Single();
            var chart = song.LoadChart();
            var scoring = ScoringChartIO.Serialize(chart);
            if (censored)
            {
                Assert.That(chart.Vocals.Parts.Single().NotePhrases.Count, Is.EqualTo(2));
                chart.ApplyCensorship();
                Assert.That(chart.Vocals.Parts.Single().NotePhrases.Count, Is.EqualTo(1));
            }
            using var settings = new TemporarySettings();
            SetSetting(settings.Current, "VoiceActivatedVocalStarPower", scenario != "censored-band");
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
                SetMember(manager, "_censorshipEnabled", censored);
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
                    SetMember(person, "EnginePreset", EnginePreset.Default);
                    SetMember(person, "IsActive", true);
                    SetMember(person, "IsScoreValid", true);
                    SetMember(person, "ColorProfile", ColorProfile.Default);
                    SetMember(person, "CameraPreset", CameraPreset.Default);
                    SetMember(person, "RockMeterPreset", RockMeterPreset.Normal);

                    Component AddPlayer(string type)
                    {
                        var component = Add(type);
                        SetMember(component, "Player", person);
                        return component;
                    }

                    Component player;
                    EngineManager.EngineContainer slot;
                    var part = parts[i];
                    if (part is "keys" or "pro-keys")
                    {
                        profile.GameMode = GameMode.ProKeys;
                        profile.CurrentInstrument = part == "keys" ? Instrument.Keys : Instrument.ProKeys;
                        if (scenario == "ensemble" && part == "keys")
                            profile.CurrentDifficulty = Difficulty.Hard;
                        player = AddPlayer(part == "keys" ? "YARG.Assets.Script.Gameplay.Player.FiveLaneKeysPlayer"
                            : "YARG.Gameplay.Player.ProKeysPlayer");
                        var keys = (KeysEngineParameters) Call(player, "GetEngineParameters");
                        if (part == "keys")
                        {
                            var track = chart.Keys.GetDifficulty(profile.CurrentDifficulty).Clone();
                            slot = engines.Register(new YargFiveLaneKeysEngine(track, chart.SyncTrack, keys, false),
                                track, chart, RockMeterPreset.Normal);
                        }
                        else
                        {
                            var track = chart.ProKeys.GetDifficulty(profile.CurrentDifficulty).Clone();
                            Assert.That(track.Notes.Last().IsGlissando, Is.True);
                            slot = engines.Register(new YargProKeysEngine(track, chart.SyncTrack, keys, false),
                                track, chart, RockMeterPreset.Normal);
                        }
                    }
                    else if (part is "vocals" or "harmonies" or "harm2")
                    {
                        profile.GameMode = GameMode.Vocals;
                        profile.CurrentInstrument = Instrument.PartyVocals;
                        if (scenario == "ensemble") profile.CurrentDifficulty = Difficulty.Medium;
                        var selection = part == "vocals" ? VocalChartSelection.Solo :
                            part == "harm2" ? VocalChartSelection.Harm2 : VocalChartSelection.Harmonies;
                        var session = new VocalSessionDefinition(selection, selection, part == "harmonies" ? 2 : 1);
                        SetMember(person, "VocalSession", session);
                        player = AddPlayer("YARG.Gameplay.Player.VocalsPlayer");
                        var parameters = (VocalsEngineParameters) Call(player, "GetEngineParameters");
                        var vocal = VocalEngineFactory.Create(chart, profile, session, parameters, VocalEngineConsumer.Gameplay);
                        slot = engines.Register(vocal.Engine, vocal.RegistrationTrack, vocal.RegistrationIndex,
                            chart, RockMeterPreset.Normal);
                    }
                    else if (scenario == "instruments" && i == 2)
                    {
                        profile.GameMode = GameMode.FourLaneDrums;
                        profile.CurrentInstrument = Instrument.ProDrums;
                        var track = chart.ProDrums.GetDifficulty(Difficulty.Expert).Clone();
                        track.SetDrumActivationFlags(profile.StarPowerActivationType);
                        player = AddPlayer("YARG.Gameplay.Player.DrumsPlayer");
                        var drums = (DrumsEngineParameters) Call(player, "GetEngineParameters");
                        slot = engines.Register(new YargDrumsEngine(track, chart.SyncTrack, drums, false, false),
                            track, chart, RockMeterPreset.Normal);
                    }
                    else
                    {
                        bool six = scenario == "instruments" && i == 1;
                        if (six)
                        {
                            profile.GameMode = GameMode.SixFretGuitar;
                            profile.CurrentInstrument = Instrument.SixFretGuitar;
                        }
                        var track = (six ? chart.SixFretGuitar : chart.FiveFretGuitar).GetDifficulty(Difficulty.Expert).Clone();
                        player = AddPlayer(six ? "YARG.Gameplay.Player.SixFretGuitarPlayer" : "YARG.Gameplay.Player.FiveFretGuitarPlayer");
                        var param = (GuitarEngineParameters) Call(player, "GetEngineParameters");
                        GuitarEngine engine = six ? new YargSixFretGuitarEngine(track, chart.SyncTrack, param, false)
                            : new YargFiveFretGuitarEngine(track, chart.SyncTrack, param, false);
                        slot = engines.Register(engine, track, chart, RockMeterPreset.Normal, -profile.InputCalibrationSeconds);
                    }
                    slot.BaseEngine.SetSpeed(1);
                    SetMember(player, "GameManager", manager);
                    if (profile.GameMode != GameMode.Vocals)
                        SetMember(player, "TrackView", Add("YARG.Gameplay.HUD.TrackView"));
                    SetMember(player, "Engine", slot.BaseEngine);
                    SetMember(player, "EngineContainer", slot);
                    SetMember(player, "EngineParams", slot.BaseEngine.BaseParameters);
                    SetMember(player, "_replayInputs", new List<GameInput>());
                    players.Add(player);
                }

                if (beforePlay != null)
                {
                    var roster = Array.CreateInstance(Find("YARG.Player.YargPlayer"), count);
                    for (int i = 0; i < count; i++)
                    {
                        roster.SetValue(GetMember(players[i], "Player"), i);
                    }
                    SetMember(manager, "YargPlayers", roster);
                    SetMember(manager, "Chart", chart);
                    beforePlay(manager, settings.Current);
                }

                engines.InitializeHappiness(true);
                var guitar = new[]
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
                var inputs = parts.Select((part, i) => InputsFor(part, i, guitar).ToArray()).ToArray();
                if (scenario == "keys-miss")
                    inputs[0] = inputs[0].Where(input => input.Time < 3).ToArray();
                var next = new int[count];
                for (int tick = -fps; tick <= duration * fps; tick++)
                {
                    double time = (double) tick / fps;
                    for (int i = 0; i < count; i++)
                    {
                        while (next[i] < inputs[i].Length && inputs[i][next[i]].Time <= time)
                            Call(players[i], "OnGameInput", inputs[i][next[i]++]);
                    }
                    Call(manager, "AwardUnisonBonuses", time);
                    foreach (var player in players) Call(player, "UpdateEngine", time);
                }

                var scores = players.Cast<object>().Select(p => (int) GetMember(p, "Score")).ToArray();
                var bonuses = players.Cast<object>().Select(p => (int) GetMember(p, "BandBonusScore")).ToArray();
                if (extended)
                {
                    var expected = scenario switch
                    {
                        "keys" => new[] { 500 },
                        "keys-miss" => new[] { 100 },
                        "pro-keys" => new[] { 360 },
                        "censored-band" => new[] { 360, 2000 },
                        "ensemble" => new[] { 500, 360, 800 },
                        "ensemble-expert" => new[] { 500, 360, 2000 },
                        _ => new[] { 2000 }
                    };
                    Assert.That(scores, Is.EqualTo(expected));
                    Assert.That(bonuses, Is.All.Zero);
                    if (parts[0] == "keys")
                    {
                        var stats = engines.Engines.First().BaseEngine.BaseStats;
                        bool missed = scenario == "keys-miss";
                        Assert.That(stats.CodaBonuses, Is.EqualTo(missed ? 0 : 300));
                        Assert.That(stats.NotesMissed, Is.EqualTo(missed ? 2 : 0));
                    }
                }
                else if (scenario == "instruments")
                {
                    Assert.That(scores, Is.EqualTo(new[] { 200, 150, 180 }));
                    Assert.That(bonuses, Is.EqualTo(new[] { 0, 50, 60 }));
                }
                else
                    Assert.That(scores.Sum() + bonuses.Sum(), Is.EqualTo(count == 1 ? 200 : 600));
                var replay = (ReplayInfo) Call(manager, "SaveReplay", (double) duration, folder);
                Assert.That(replay, Is.Not.Null);
                Assert.That(replay.BandScore, Is.EqualTo(scores.Sum() + bonuses.Sum()));
                File.WriteAllLines(Path.Combine(folder, "live.csv"), scores.Select((s, i) => $"{s},{bonuses[i]}"));
                afterSave?.Invoke(manager, replay);
                Call(Find("YARG.Replays.ReplayContainer"), "RemoveReplay", replay.FilePath);

                // Analyze the saved file as-is, without restoring any live state.
                var (status, info, data) = ReplayIO.TryDeserialize(replay.FilePath, default);
                Assert.That(status, Is.EqualTo(ReplayReadResult.Valid));
                Assert.That(info.ReplayVersion, Is.EqualTo(22));
                Assert.That(info.EngineVersion, Is.EqualTo(11));
                for (int i = 0; i < count; i++)
                {
                    var person = GetMember(players[i], "Player");
                    var live = (YargProfile) GetMember(person, "Profile");
                    if (live.GameMode == GameMode.Vocals)
                    {
                        var session = (VocalSessionDefinition) GetMember(person, "VocalSession");
                        var saved = VocalReplaySessionResolver.Resolve(chart, info, data.Frames[i]);
                        Assert.That(saved.EffectiveSelection, Is.EqualTo(session.EffectiveSelection));
                        Assert.That(saved.MicCount, Is.EqualTo(session.MicCount));
                    }
                    Assert.That(data.Frames[i].Profile.CurrentDifficulty, Is.EqualTo(live.CurrentDifficulty));
                    Assert.That(data.Frames[i].Profile.CurrentInstrument, Is.EqualTo(live.CurrentInstrument));
                    Assert.That(data.Frames[i].Profile.InputCalibrationMilliseconds, Is.EqualTo(live.InputCalibrationMilliseconds));
                }
                Assert.That(info.CensorshipEnabled, Is.EqualTo(censored));
                File.WriteAllBytes(Path.Combine(folder, "scoring.bin"), scoring);
                foreach (int rate in new[] { 30, 60, 120, 144 })
                {
                    Check(song.LoadChart(), rate);
                    Check(ScoringChartIO.Deserialize(scoring), rate);
                }

                void Check(SongChart source, int rate)
                {
                    if (info.CensorshipEnabled)
                    {
                        source.ApplyCensorship();
                    }
                    var results = ReplayAnalyzer.AnalyzeReplay(source, info, data, rate);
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

        private static IEnumerable<GameInput> InputsFor(string part, int index, GameInput[] guitar)
        {
            if (part == "keys")
            {
                foreach (int time in new[] { 1, 2, 3 })
                {
                    yield return GameInput.Create(time, ProKeysAction.GreenKey, true);
                    yield return GameInput.Create(time, ProKeysAction.RedKey, true);
                    yield return GameInput.Create(time + .1, ProKeysAction.GreenKey, false);
                    yield return GameInput.Create(time + .1, ProKeysAction.RedKey, false);
                }
            }
            else if (part == "pro-keys")
            {
                yield return GameInput.Create(1, ProKeysAction.Key1, true);
                yield return GameInput.Create(1.1, ProKeysAction.Key1, false);
                yield return GameInput.Create(3, ProKeysAction.Key8, true);
                yield return GameInput.Create(3.1, ProKeysAction.Key8, false);
            }
            else if (part is "vocals" or "harmonies" or "harm2")
            {
                for (int tick = 60; tick < 165; tick++)
                {
                    if (tick < 105 && part != "harm2")
                        yield return new GameInput(tick / 60d, PartyVocalsInput.Pack(0, VocalsAction.Pitch), 60f);
                    if (tick >= 120 && part != "vocals")
                        yield return new GameInput(tick / 60d, PartyVocalsInput.Pack(part == "harm2" ? 0 : 1, VocalsAction.Pitch), 60f);
                }
            }
            else if (part == "instruments" && index == 2)
            {
                foreach (int time in new[] { 1, 2, 3 })
                    yield return GameInput.Create(time, DrumsAction.RedDrum, 1f);
            }
            else
            {
                foreach (var input in guitar) yield return input;
            }
        }
    }
}
