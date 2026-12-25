using System.Text.Json;
using System.Text.Json.Serialization;
using YARG.Core;
using YARG.Core.Chart;
using YARG.Core.Engine;
using YARG.Core.Engine.Vocals;
using YARG.Core.Game;
using YARG.Core.Replays.Analyzer;

namespace YARL.Verification;

[JsonConverter(typeof(ReferenceConverter))]
internal union ExpertReference(ExpertScore, ReferenceFailure, NotApplicable);
internal readonly record struct ExpertScore(long Value);
internal readonly record struct NotApplicable;

internal enum ReferenceFailure
{
    MissingExpertDifficulty,
    EmptyPart,
    UnsupportedMode,
    BotMissed,
    InvalidStats,
    CalculationFailed
}

internal static class ExpertBandReference
{
    public static ExpertReference Calculate(ReplayAnalyzer analyzer)
    {
        var chart = analyzer.Chart;
        var manager = new EngineManager();
        // Canonicalize only the reference. Keep duplicate slots and the recorded result order.
        foreach (var slot in analyzer.Slots.OrderBy(s => s.Instrument).ThenBy(s => s.Mode)
                     .ThenBy(s => (s as VocalReplaySlot)?.Session.EffectiveSelection))
        {
            var bot = slot.CloneProfile();
            bot.CurrentDifficulty = Difficulty.Expert;
            bot.IsBot = true;
            bot.LeftyFlip = false;
            bot.StarPowerActivationType = StarPowerActivationType.RightmostNote;

            var session = slot is VocalReplaySlot vocals ? ExpertSession(chart, vocals.Session) : null;
            var parameters = EnginePreset.Default.CreateParameters(bot, session);
            if (parameters is null)
            {
                return ReferenceFailure.UnsupportedMode;
            }

            switch (ReplayEngineFactory.RegisterBot(manager, chart, slot, bot, parameters, session))
            {
                case BotRegistrationResult.Registered:
                    break;
                case BotRegistrationResult.MissingDifficulty:
                    return ReferenceFailure.MissingExpertDifficulty;
                case BotRegistrationResult.EmptyPart:
                    return ReferenceFailure.EmptyPart;
                default:
                    return ReferenceFailure.UnsupportedMode;
            }
        }

        foreach (var slot in manager.Engines)
        {
            slot.BaseEngine.SetSpeed(1);
        }
        manager.InitializeHappiness(true);
        const int fps = 60;
        var end = chart.GetEndTime() + 3;
        for (var frame = -fps; frame <= end * fps; frame++)
        {
            manager.UpdateEngines((double)frame / fps);
        }

        long total = 0;
        foreach (var slot in manager.Engines)
        {
            var stats = slot.BaseEngine.BaseStats;
            if (CheckStats(stats) is { } failure)
            {
                return failure;
            }
            total += (long)stats.TotalScore + stats.BandBonusScore;
        }
        return total > 0 ? new ExpertScore(total) : ReferenceFailure.InvalidStats;
    }

    internal static ReferenceFailure? CheckStats(BaseStats stats)
    {
        // A negative miss count means the engine counted more hits than the chart contains.
        if (stats.NotesMissed < 0 || stats.NotesHit < 0 || stats.TotalNotes <= 0)
        {
            return ReferenceFailure.InvalidStats;
        }
        return stats.NotesMissed > 0 ? ReferenceFailure.BotMissed : null;
    }

    private static VocalSessionDefinition ExpertSession(SongChart chart, VocalSessionDefinition recorded)
    {
        // Bot mic i targets part i, so a one-mic HARM3 performance still needs three reference slots.
        var parts = chart.GetVocalsTrack(recorded.SourceInstrument).Parts;
        int microphones = 1;
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i].NotePhrases.Count > 0)
            {
                microphones = i + 1;
            }
        }
        return new VocalSessionDefinition(recorded.EffectiveSelection, recorded.EffectiveSelection, microphones);
    }
}

internal sealed class ReferenceConverter : JsonConverter<ExpertReference>
{
    public override ExpertReference Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) =>
        reader.TokenType switch
        {
            JsonTokenType.Number => new ExpertScore(reader.GetInt64()),
            JsonTokenType.String => Enum.Parse<ReferenceFailure>(reader.GetString()!),
            JsonTokenType.Null => new NotApplicable(),
            _ => throw new JsonException()
        };

    public override void Write(Utf8JsonWriter writer, ExpertReference reference, JsonSerializerOptions options)
    {
        switch (reference)
        {
            case ExpertScore score:
                writer.WriteNumberValue(score.Value);
                break;
            case ReferenceFailure failure:
                writer.WriteStringValue(failure.ToString());
                break;
            case NotApplicable:
                writer.WriteNullValue();
                break;
        }
    }
}
