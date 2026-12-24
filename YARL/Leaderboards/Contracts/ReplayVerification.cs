namespace YARL.Leaderboards.Contracts;

public sealed record ReplayVerification(
    string SongHash,
    int ReplayVersion,
    int EngineVersion,
    int ValidatorEngineVersion,
    bool ScoreVerified,
    int RecordedBandScore,
    long CalculatedBandScore,
    PlayerVerification[] Players,
    string Eligibility,
    string[] Reasons);

public sealed record PlayerVerification(
    int Slot,
    string Instrument,
    string GameMode,
    string Difficulty,
    int RecordedScore,
    int CalculatedScore,
    bool StatsMatch);
