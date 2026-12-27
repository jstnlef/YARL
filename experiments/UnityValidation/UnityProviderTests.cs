using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using YARG.Core;
using YARG.Core.Game;
using YARG.Core.Replays;
using YARG.Core.Song;
using YARG.Leaderboards;
using static YARG.Tests.EditMode.ProductionObjects;

namespace YARG.Tests.EditMode
{
    public sealed class UnityProviderTests
    {
        private static string Recording(string scenario) => Directory.GetFiles(
            Path.Combine(Environment.GetEnvironmentVariable("YARL_UNITY_OUTPUT"), scenario), "*.replay").Single();

        private static Task<LeaderboardClient> Connect(string variable)
        {
            var address = new Uri(Environment.GetEnvironmentVariable(variable));
            Assert.IsTrue(address.IsLoopback);
            return LeaderboardClient.ConnectAsync(address);
        }

        [SetUp]
        public void RequireIsolatedProviders()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("YARL_PILOT")))
            {
                Assert.Ignore("Run providers.py to start both disposable providers.");
            }
        }

        private static ReplaySubmission Attempt(LeaderboardClient pilot, string scenario, params string[] accounts)
        {
            string path = Recording(scenario);
            var hash = ReplayIO.TryReadMetadata(path).Info.SongChecksum;
            return new ReplaySubmission(pilot.BaseAddress, Guid.NewGuid(), hash, accounts,
                File.ReadAllBytes(path), File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(path), "scoring.bin")),
                "Unity test", new SongDisplayMetadata { Album = "Synthetic" });
        }

        [Test]
        public async Task PilotSubmissionsMatchThePublicBoardsAndPersonalPages()
        {
            using var pilot = await Connect("YARL_PILOT");
            string password = Guid.NewGuid().ToString("N");
            var session = await pilot.SignInAsync("Player_1", password, true);
            var id = session.Account.AccountId;
            var single = Attempt(pilot, "solo", id);
            var group = Attempt(pilot, "band", id, null);
            var hash = single.SongHash;
            Assert.IsTrue(pilot.Provider.SupportsReplayPublishing);
            var individual = (await pilot.SubmitAsync(single, new[] { session }, publishReplay: true)).Results.Single();
            Assert.AreEqual("credited", individual.Outcome);
            Assert.AreEqual(0, individual.Slot);
            var receipt = await pilot.SubmitAsync(group, new[] { session, null });
            var shared = receipt.Results.Single();
            Assert.AreEqual("credited", shared.Outcome);
            Assert.IsNull(shared.Slot);
            Assert.IsTrue(shared.PersonalBest.Value);

            var pauses = Attempt(pilot, "excessive-pauses", id, null);
            var denied = (await pilot.SubmitAsync(pauses, new[] { session, null })).Results.Single();
            Assert.AreEqual("rejected", denied.Outcome);
            CollectionAssert.Contains(denied.Reasons, "excessive_pauses");

            await pilot.LogoutAsync(session);
            session = await pilot.SignInAsync("Player_1", password, false);
            var retry = await pilot.SubmitAsync(group, new[] { session, null });
            Assert.AreEqual(receipt.SubmissionId, retry.SubmissionId);
            Assert.AreEqual(shared.Standing.EntryId, retry.Results.Single().Standing.EntryId);
            var duplicate = Attempt(pilot, "band", id, null);
            var conflict = Assert.ThrowsAsync<ProviderException>(() => pilot.SubmitAsync(duplicate, new[] { session, null }));
            Assert.AreEqual("replay_already_submitted", conflict.Code);

            var part = new SoloBoard(GameMode.FiveFretGuitar, Instrument.FiveFretGuitar, Difficulty.Expert);
            var solo = (await pilot.GetSoloAsync(hash, part)).Entries.Single();
            var band = (await pilot.GetBandAsync(hash)).Entries.Single(entry => entry.Includes(session.Account));
            Assert.AreEqual(individual.Standing.EntryId, solo.EntryId);
            Assert.AreEqual(shared.Standing.EntryId, band.EntryId);
            Assert.AreEqual(200, solo.Score);
            Assert.AreEqual("Default", solo.EnginePreset);
            Assert.AreEqual(600, band.Score);
            Assert.AreEqual(700, band.ExpertReferenceScore);
            Assert.IsTrue(band.Slots[1].IsGuest);
            Assert.IsNull(band.ReplayUrl);
            Assert.IsNotEmpty(solo.ReplayUrl);
            Assert.AreEqual(individual.Standing.ReplayUrl, solo.ReplayUrl);
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                var replay = await ReplayDownload.DownloadAsync(pilot.BaseAddress, solo, path, default);
                Assert.AreEqual(hash, replay.SongChecksum);
                CollectionAssert.AreEqual(File.ReadAllBytes(Recording("solo")), File.ReadAllBytes(path));
            }
            finally
            {
                File.Delete(path);
            }

            var account = await pilot.GetProfileAsync(session);
            Assert.IsTrue(solo.Includes(account));
            Assert.IsTrue(band.Includes(account));
            var first = await pilot.GetSummaryAsync(session, hash, limit: 1);
            Assert.IsNotEmpty(first.NextCursor);
            var second = await pilot.GetSummaryAsync(session, hash, 1, first.NextCursor);
            Assert.AreEqual(band.EntryId, first.Entries.Single().EntryId);
            Assert.AreEqual(solo.EntryId, second.Entries.Single().EntryId);
            Assert.AreEqual(solo.ReplayUrl, second.Entries.Single().ReplayUrl);
            Assert.IsNull(second.NextCursor);

            await pilot.LogoutAsync(session);
            var error = Assert.ThrowsAsync<ProviderException>(() => pilot.GetSummaryAsync(session, hash));
            Assert.AreEqual("session_expired", error.Code);
            Assert.AreEqual(solo.EntryId, (await pilot.GetSoloAsync(hash, part)).Entries.Single().EntryId);
        }

        [Test]
        public async Task OfflineBandRecoversIndependentlyAtTwoProviders()
        {
            using var pilot = await Connect("YARL_PILOT");
            using var community = await Connect("YARL_COMMUNITY");
            var settings = new LeaderboardSettings { Tokens = new LeaderboardSettingsTests.Tokens() };
            settings.Add(pilot.BaseAddress, "Pilot");
            settings.Add(community.BaseAddress, "Club");
            var first = Guid.NewGuid();
            var second = Guid.NewGuid();
            string password = Guid.NewGuid().ToString("N");
            var alice = await pilot.SignInAsync("Offline_1", password, true);
            var bob = await pilot.SignInAsync("Offline_2", password, true);
            var club = await community.SignInAsync("ClubPlayer", Guid.NewGuid().ToString("N"), false);
            foreach (var link in new[] { await settings.LinkAsync(first, alice), await settings.LinkAsync(second, bob) })
            {
                link.Submissions = SubmissionMode.Automatic;
                link.PublishReplays = true;
            }
            // The second person is a guest only at the club, so this destination must ask.
            (await settings.LinkAsync(first, club)).Submissions = SubmissionMode.Automatic;
            string folder = Environment.GetEnvironmentVariable("YARL_FLOW");
            string path = Path.Combine(folder, "queue");
            var queue = new SubmissionQueue(path, settings);
            var replay = await PlayOffline(settings, queue, folder, first, second, community.BaseAddress);
            CheckLocalHistory(folder, replay, first, second);
            var hash = replay.SongChecksum;
            Assert.IsEmpty((await pilot.GetSummaryAsync(alice, hash)).Entries);
            Assert.IsEmpty((await community.GetBandAsync(hash)).Entries);
            await pilot.LogoutAsync(bob);

            // Reopen both saved preferences and the on-disk queue before reconnecting.
            settings = LeaderboardSettingsTests.Reload(settings);
            queue = new SubmissionQueue(path, settings);
            var pending = await queue.HistoryAsync(0, 10);
            Assert.AreEqual(2, pending.Count);
            Assert.IsTrue(pending.All(item => item.State == SubmissionState.Queued));
            var keys = pending.ToDictionary(item => item.Provider, item => item.Key);
            Assert.AreNotEqual(keys[pilot.BaseAddress], keys[community.BaseAddress]);
            await queue.ProcessAsync(DateTimeOffset.UtcNow, CancellationToken.None);
            var held = (await queue.HistoryAsync(0, 10)).ToDictionary(item => item.Provider);
            Assert.AreEqual(SubmissionState.SignInRequired, held[pilot.BaseAddress].State);
            Assert.IsFalse(settings.FindLink(pilot.BaseAddress, first).RequiresSignIn);
            Assert.IsTrue(settings.FindLink(pilot.BaseAddress, second).RequiresSignIn);
            Assert.IsEmpty((await pilot.GetSummaryAsync(alice, hash)).Entries);
            var interrupted = held[community.BaseAddress];
            Assert.AreEqual(SubmissionState.Retrying, interrupted.State);
            Assert.IsEmpty((await community.GetBandAsync(hash)).Entries);

            // The second upload is credited, but the connection drops before the receipt arrives.
            queue.RequestRetry(interrupted);
            await queue.ProcessAsync(DateTimeOffset.UtcNow, CancellationToken.None);
            Assert.AreEqual(600, (await community.GetBandAsync(hash)).Entries.Single().Score);
            queue = new SubmissionQueue(path, settings);
            var lost = (await queue.HistoryAsync(0, 10)).Single(item => item.Provider == community.BaseAddress);
            Assert.AreEqual(SubmissionState.Retrying, lost.State);
            Assert.AreEqual(interrupted.Key, lost.Key);
            queue.RequestRetry(lost);
            await queue.ProcessAsync(DateTimeOffset.UtcNow, CancellationToken.None);
            var partial = (await queue.HistoryAsync(0, 10)).ToDictionary(item => item.Provider);
            Assert.AreEqual(SubmissionState.SignInRequired, partial[pilot.BaseAddress].State);
            var decision = partial[community.BaseAddress];
            Assert.AreEqual(SubmissionState.Completed, decision.State);
            Assert.AreEqual(keys[community.BaseAddress].ToString("D"), decision.SubmissionId);
            var band = decision.Results.Single(result => result.Slot == null);
            Assert.AreEqual(replay.BandScore, band.Score);
            Assert.IsNull(band.ExpertPercentage);
            Assert.AreEqual(200, decision.Results.Single(result => result.Slot == 0).Score);
            Assert.AreEqual("guest", decision.Results.Single(result => result.Slot == 1).Reasons.Single());

            bob = await pilot.SignInAsync("Offline_2", password, false);
            await settings.LinkAsync(second, bob);
            using (var stop = new CancellationTokenSource(TimeSpan.FromSeconds(45)))
            {
                queue.Updated += (key, status) =>
                {
                    if (key == keys[pilot.BaseAddress] && status.State == SubmissionState.Completed)
                    {
                        stop.Cancel();
                    }
                };
                await queue.RunAsync(stop.Token);
            }
            var history = await new SubmissionQueue(path, settings).HistoryAsync(0, 10);
            Assert.AreEqual(2, history.Count);
            foreach (var item in history)
            {
                Assert.AreEqual(keys[item.Provider], item.Key);
                Assert.AreEqual(SubmissionState.Completed, item.State);
                Assert.IsFalse(item.CanRetry);
            }
            var ranked = history.Single(item => item.Provider == pilot.BaseAddress);
            var standing = (await pilot.GetSummaryAsync(bob, hash)).Entries.Single();
            Assert.AreEqual(ranked.SubmissionId, standing.EntryId);
            Assert.IsTrue(standing.Includes(alice.Account));
            Assert.IsNotEmpty(standing.ReplayUrl);
            Assert.AreEqual(standing.Rank, ranked.Results.Single().Rank);
            Assert.AreEqual(600d / 700 * 100, ranked.Results.Single().ExpertPercentage.Value, 0.0001);
            Assert.IsEmpty(Directory.GetDirectories(path));
            CheckLocalHistory(folder, replay, first, second);
        }

        private static IDisposable LocalDatabase(string folder) =>
            (IDisposable) Activator.CreateInstance(Find("YARG.Scores.ScoreDatabase"), Path.Combine(folder, "scores.db"));

        private static void SaveLocalHistory(UnityEngine.Component manager, string folder, ReplayInfo replay)
        {
            using var db = LocalDatabase(folder);
            var scores = Find("YARG.Scores.ScoreContainer");
            var globals = Find("YARG.GlobalVariables");
            var previousDb = GetMember(scores, "_db");
            var previousInstance = GetMember(globals, "Instance");
            try
            {
                SetMember(scores, "_db", db);
                SetMember(globals, "Instance", manager.gameObject.AddComponent(globals));
                Call(manager, "RecordScores", replay);
            }
            finally
            {
                SetMember(globals, "Instance", previousInstance);
                SetMember(scores, "_db", previousDb);
            }
        }

        private static void CheckLocalHistory(string folder, ReplayInfo replay, Guid first, Guid second)
        {
            using var db = LocalDatabase(folder);
            var game = ((IEnumerable) Call(db, "QueryAllScores")).Cast<object>().Single();
            Assert.AreEqual(replay.BandScore, GetMember(game, "BandScore"));
            CollectionAssert.AreEqual(replay.ReplayChecksum.HashBytes, (byte[]) GetMember(game, "ReplayChecksum"));
            var players = ((IEnumerable) Call(db, "QueryAllPlayerScoreRecords")).Cast<object>();
            CollectionAssert.AreEquivalent(new[] { first, second }, players.Select(p => (Guid) GetMember(p, "PlayerId")));
            var (status, info, _) = ReplayIO.TryDeserialize(replay.FilePath, default);
            Assert.AreEqual(ReplayReadResult.Valid, status);
            Assert.AreEqual(replay.ReplayChecksum, info.ReplayChecksum);
        }

        private static async Task<ReplayInfo> PlayOffline(LeaderboardSettings settings, SubmissionQueue queue, string folder,
            Guid first, Guid second, Uri community)
        {
            // Offline play uses the game's normal capture and score screen code, with no running sender.
            var saved = new TaskCompletionSource<bool>();
            int queued = 0;
            queue.Updated += (_, status) =>
            {
                if (status.State == SubmissionState.Queued && ++queued == 2)
                {
                    saved.TrySetResult(true);
                }
                if (status.State == SubmissionState.Failed)
                {
                    saved.TrySetException(new IOException("Could not save the offline submission."));
                }
            };
            ReplayInfo local = null;
            IDisposable performance = null;
            try
            {
                UnityReplayTests.Record("band", 2, 60, 0, 1, folder, (manager, current) =>
                {
                    SetMember(current, "Leaderboards", settings);
                    var roster = (IList) GetMember(manager, "YargPlayers");
                    ((YargProfile) GetMember(roster[0], "Profile")).Id = first;
                    ((YargProfile) GetMember(roster[1], "Profile")).Id = second;
                    Call(manager, "PrepareSubmissions");
                    Call(manager, "CaptureScoringChart");
                }, (manager, replay) =>
                {
                    local = replay;
                    performance = (IDisposable) Call(manager, "CompleteSubmissions", replay, "Unity test", queue);
                    Assert.IsNotNull(performance);
                    SaveLocalHistory(manager, folder, replay);
                    Assert.AreEqual(community, GetMember(performance, "NextProvider"));
                    Assert.IsFalse((bool) GetMember(performance, "NextReplayPublic"));
                    Call(performance, "Resolve", community, true);
                    Assert.IsNull(GetMember(performance, "NextProvider"));
                });
                Assert.AreSame(saved.Task, await Task.WhenAny(saved.Task, Task.Delay(TimeSpan.FromSeconds(10))),
                    "Both providers must have a queued attempt before reconnecting.");
                await saved.Task;
                return local;
            }
            finally
            {
                performance?.Dispose();
            }
        }

        [Test]
        public async Task BandRetryRenewsOnlyTheRevokedSession()
        {
            using var pilot = await Connect("YARL_PILOT");
            var first = await pilot.SignInAsync("Player_2", Guid.NewGuid().ToString("N"), true);
            var password = Guid.NewGuid().ToString("N");
            var second = await pilot.SignInAsync("Player_3", password, true);
            var attempt = Attempt(pilot, "paused", first.Account.AccountId, second.Account.AccountId);
            await pilot.LogoutAsync(second);
            var error = Assert.ThrowsAsync<ProviderException>(() => pilot.SubmitAsync(attempt, new[] { first, second }, publishReplay: true));
            Assert.AreEqual("session_expired", error.Code);
            Assert.AreEqual("participants[1].token", error.Errors.Keys.Single());
            Assert.IsEmpty((await pilot.GetSummaryAsync(first, attempt.SongHash)).Entries);

            second = await pilot.SignInAsync("Player_3", password, false);
            Assert.IsEmpty((await pilot.GetSummaryAsync(second, attempt.SongHash)).Entries);
            var receipt = await pilot.SubmitAsync(attempt, new[] { first, second }, publishReplay: true);
            var result = receipt.Results.Single();
            Assert.AreEqual("credited", result.Outcome);
            Assert.IsNull(result.Slot);
            Assert.IsNotEmpty(result.Standing.ReplayUrl);
            foreach (var session in new[] { first, second })
            {
                var page = await pilot.GetSummaryAsync(session, attempt.SongHash);
                Assert.AreEqual(result.Standing.EntryId, page.Entries.Single().EntryId);
                await pilot.LogoutAsync(session);
            }
        }

        [Test]
        public async Task RedirectLeavesTheOtherProviderAndLocalReplayUsable()
        {
            using var pilot = await Connect("YARL_PILOT");
            var redirect = new Uri(new Uri(Environment.GetEnvironmentVariable("YARL_COMMUNITY")), "/redirect/");
            Assert.IsTrue(redirect.IsLoopback);
            Assert.ThrowsAsync<InvalidDataException>(() => LeaderboardClient.ConnectAsync(redirect));

            var (result, info, data) = ReplayIO.TryDeserialize(Recording("band"), default);
            Assert.AreEqual(ReplayReadResult.Valid, result);
            Assert.AreEqual(2, data.PlayerCount);
            Assert.AreEqual(600, info.BandScore);
            Assert.IsTrue((await pilot.GetSongStatusAsync(info.SongChecksum)).SongEligible);
        }

        [Test]
        public async Task ProvidersDisagreeOnCatalogMembershipAndScoringPolicy()
        {
            using var pilot = await Connect("YARL_PILOT");
            using var community = await Connect("YARL_COMMUNITY");
            var source = Recording("ensemble-expert");
            var hash = ReplayIO.TryReadMetadata(source).Info.SongChecksum;
            Assert.IsFalse((await pilot.GetSongStatusAsync(hash)).SongEligible);
            var error = Assert.ThrowsAsync<ProviderException>(() => pilot.GetBandAsync(hash));
            Assert.AreEqual("board_not_found", error.Code);

            var missing = HashWrapper.FromString(new string('0', 40));
            Assert.IsFalse((await community.GetSongStatusAsync(missing)).SongEligible);
            error = Assert.ThrowsAsync<ProviderException>(() => community.GetBandAsync(missing));
            Assert.AreEqual("board_not_found", error.Code);
            var status = await community.GetSongStatusAsync(hash);
            Assert.IsTrue(status.SongEligible);
            Assert.IsFalse(status.SubmissionAllowed);
            var band = (await community.GetBandAsync(hash)).Entries.Single();
            Assert.AreEqual(2860, band.Score);
            Assert.IsNull(band.ExpertPercentage);
            Assert.IsTrue(band.Slots.First().IsGuest);
            Assert.IsTrue(band.Slots.Last().IsGuest);

            var keysOnGuitar = new SoloBoard(GameMode.FiveFretGuitar, Instrument.Keys, Difficulty.Expert);
            Assert.IsEmpty((await community.GetSoloAsync(hash, keysOnGuitar)).Entries);
            var part = new SoloBoard(GameMode.ProKeys, Instrument.ProKeys, Difficulty.Expert);
            Assert.IsEmpty((await community.GetSoloAsync(hash, part)).Entries);
            var preset = community.Provider.EnginePresets[1];
            var solo = (await community.GetSoloAsync(hash, part, preset)).Entries.Single();
            Assert.AreEqual(360, solo.Score);
            Assert.AreEqual(band.Slots[1].AccountId, solo.Slots.Single().AccountId);
            Assert.AreEqual(band.ReplayUrl, solo.ReplayUrl);

            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                var replay = await ReplayDownload.DownloadAsync(community.BaseAddress, solo, path, default);
                Assert.AreEqual(3, replay.Stats.Length);
                Assert.AreEqual(band.Score, replay.BandScore);
                Assert.AreEqual(solo.Score, replay.Stats[1].Score);
                CollectionAssert.AreEqual(File.ReadAllBytes(source), File.ReadAllBytes(path));
            }
            finally
            {
                File.Delete(path);
            }
        }
    }
}
