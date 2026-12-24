namespace YARL.Leaderboards.Contracts;

public sealed record ReplayVerification(
    string SongHash,
    int ReplayVersion,
    int EngineVersion,
    int ValidatorEngineVersion,
    bool ScoreVerified,
    int ReplayHeaderScore,
    long CalculatedPlayerTotal,
    long BandBonusScore,
    long CalculatedBandScore,
    long? ExpertReferenceScore,
    double? NormalizedBandPercent,
    PlayerVerification[] Players,
    string Ruleset,
    string ReplayEligibility,
    string Eligibility,
    string[] Reasons);

public sealed record PlayerVerification(
    int Slot,
    string Instrument,
    string GameMode,
    string Difficulty,
    int RecordedScore,
    int CalculatedScore,
    int RecordedBandBonus,
    int CalculatedBandBonus,
    bool StatsMatch);
