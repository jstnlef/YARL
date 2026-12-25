using System.Globalization;
using System.Text.Json.Serialization;
using YARL.Accounts;
using YARL.Standings;

namespace YARL.Api;

internal sealed record SubmissionResponse(string SubmissionId, string SongHash, string Ruleset, string Outcome)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string[]? Reasons { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public bool? PersonalBest { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public StandingResponse? Standing { get; init; }

    public static SubmissionResponse From(SubmissionDecision decision, AccountStore accounts)
    {
        var id = decision.SubmissionId.ToString(CultureInfo.InvariantCulture);
        var board = decision.Board;
        if (decision.Standing is not { } standing)
        {
            return new(id, board.Song.Value, board.Ruleset, "rejected")
            {
                Reasons = decision.Reasons.Select(ReplayVerification.Code).ToArray()
            };
        }

        var players = accounts.Lookup(standing.Slots.Select(s => s.AccountId).OfType<string>());
        return new(id, board.Song.Value, board.Ruleset, "credited")
        {
            PersonalBest = decision.PersonalBest,
            Standing = StandingResponse.From(standing, players)
        };
    }
}

internal sealed record StandingResponse(string EntryId, string SongHash, string Ruleset, int Rank, long Score,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? ExpertReferenceScore,
    SlotResponse[] Slots)
{
    public static StandingResponse From(Standing standing, IReadOnlyDictionary<string, Account> players) =>
        new(standing.EntryId.ToString(CultureInfo.InvariantCulture), standing.Board.Song.Value,
            standing.Board.Ruleset, standing.Rank, standing.Score, standing.ExpertReferenceScore,
            standing.Slots.Select(s => new SlotResponse(s.Part.Mode.ToString(), s.Part.Instrument.ToString(),
                s.Part.Difficulty.ToString(), s.Part.VocalSelection?.ToString(),
                s.AccountId is { } id ? players[id] : null)).ToArray());
}

internal sealed record SlotResponse(string GameMode, string Instrument, string Difficulty,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? VocalSelection, Account? Account);
