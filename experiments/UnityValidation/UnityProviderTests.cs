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

        [Test]
        public async Task PilotCreditsMatchThePublicBoardsAndPersonalPages()
        {
            using var pilot = await Connect("YARL_PILOT");
            var hash = ReplayIO.TryReadMetadata(Recording("solo")).Info.SongChecksum;
            Assert.IsTrue((await pilot.GetSongStatusAsync(hash)).SubmissionAllowed);
            var part = new SoloBoard(GameMode.FiveFretGuitar, Instrument.FiveFretGuitar, Difficulty.Expert);
            var solo = (await pilot.GetSoloAsync(hash, part)).Entries.Single();
            var band = (await pilot.GetBandAsync(hash)).Entries.Single();
            Assert.AreEqual(200, solo.Score);
            Assert.AreEqual("Default", solo.EnginePreset);
            Assert.AreEqual(600, band.Score);
            Assert.AreEqual(700, band.ExpertReferenceScore);
            Assert.IsTrue(band.Slots[1].IsGuest);
            Assert.IsNull(band.ReplayUrl);

            var session = await pilot.SignInAsync("Player_1", Environment.GetEnvironmentVariable("YARL_TEST_PASSWORD"), false);
            var account = await pilot.GetProfileAsync(session);
            Assert.IsTrue(solo.Includes(account));
            Assert.IsTrue(band.Includes(account));
            var first = await pilot.GetSummaryAsync(session, hash, limit: 1);
            Assert.IsNotEmpty(first.NextCursor);
            var second = await pilot.GetSummaryAsync(session, hash, 1, first.NextCursor);
            Assert.AreEqual(band.EntryId, first.Entries.Single().EntryId);
            Assert.AreEqual(solo.EntryId, second.Entries.Single().EntryId);
            Assert.IsNull(second.NextCursor);

            await pilot.LogoutAsync(session);
            var error = Assert.ThrowsAsync<ProviderException>(() => pilot.GetSummaryAsync(session, hash));
            Assert.AreEqual("session_expired", error.Code);
            Assert.AreEqual(solo.EntryId, (await pilot.GetSoloAsync(hash, part)).Entries.Single().EntryId);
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
            var page = await pilot.GetBandAsync(info.SongChecksum);
            Assert.AreEqual(info.BandScore, page.Entries.Single().Score);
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
