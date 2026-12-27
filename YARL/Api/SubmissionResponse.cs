using System.Globalization;
using System.Text.Json.Serialization;
using YARL.Accounts;
using YARL.Standings;

namespace YARL.Api;

internal sealed record SubmissionResponse(string SubmissionId, string SongHash, SubmissionResult[] Results)
{
    public static SubmissionResponse From(SubmissionDecision decision, AccountStore accounts)
    {
        var id = decision.SubmissionId.ToString(CultureInfo.InvariantCulture);
        // The pilot makes one decision per upload. Other providers can also credit individual band members.
        int? slot = decision.Board.Solo.HasValue ? 0 : null;
        SubmissionResult result;
        if (decision.Standing is { } standing)
        {
            var players = accounts.Lookup(standing.Slots.Select(s => s.AccountId).OfType<string>());
            result = new(slot, "credited")
            {
                PersonalBest = decision.PersonalBest,
                Standing = StandingResponse.From(standing, players)
            };
        }
        else
        {
            result = new(slot, "rejected")
            {
                Reasons = decision.Reasons.Select(ReplayVerification.Code).ToArray()
            };
        }
        return new(id, decision.Board.Song.Value, [result]);
    }
}

internal sealed record SubmissionResult([property: JsonRequired] int? Slot, string Outcome)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? Reasons { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? PersonalBest { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StandingResponse? Standing { get; init; }
}

internal sealed record StandingResponse(string EntryId, string SongHash, int Rank, long Score,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? ExpertReferenceScore,
    SlotResponse[] Slots,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? EnginePreset = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReplayUrl = null)
{
    public static StandingResponse From(Standing standing, IReadOnlyDictionary<string, Account> players) =>
        new(standing.EntryId.ToString(CultureInfo.InvariantCulture), standing.Board.Song.Value,
            standing.Rank, standing.Score, standing.ExpertReferenceScore,
            standing.Slots.Select(s => new SlotResponse(s.Part.Mode.ToString(), s.Part.Instrument.ToString(),
                s.Part.Difficulty.ToString(), s.Part.VocalSelection?.ToString(),
                s.AccountId is { } id ? players[id] : null)).ToArray(),
            standing.Board.Solo.HasValue ? ProviderInfoResponse.PilotPreset : null,
            standing.HasReplay ? $"leaderboards/replays/{standing.EntryId}" : null);
}

internal sealed record SlotResponse(string GameMode, string Instrument, string Difficulty,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? VocalSelection, Account? Account);
