using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;
using YARG.Core;
using YARG.Core.Replays;
using YARG.Leaderboards;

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

            var guitar = ReplayIO.TryReadMetadata(Recording("solo")).Info.SongChecksum;
            Assert.IsFalse((await community.GetSongStatusAsync(guitar)).SongEligible);
            error = Assert.ThrowsAsync<ProviderException>(() => community.GetBandAsync(guitar));
            Assert.AreEqual("board_not_found", error.Code);
            Assert.IsFalse(community.Provider.SupportsAccounts);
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
