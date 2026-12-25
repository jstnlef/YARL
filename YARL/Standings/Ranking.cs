namespace YARL.Standings;

internal readonly record struct Result(long Id, string Competitor, long Score, long? Reference)
{
    public int CompareScore(Result other)
    {
        // Preserve exact ties even when different lineups have different Expert totals.
        var left = (Int128) Score * (other.Reference ?? 1);
        var right = (Int128) other.Score * (Reference ?? 1);
        return left.CompareTo(right);
    }
}

internal static class Ranking
{
    private static Dictionary<string, Result> PersonalBests(IEnumerable<Result> history)
    {
        var best = new Dictionary<string, Result>(StringComparer.Ordinal);
        foreach (var result in history)
        {
            if (!best.TryGetValue(result.Competitor, out var previous) || Compare(result, previous) < 0)
            {
                best[result.Competitor] = result;
            }
        }

        return best;
    }

    public static (Result Best, int Rank) ForCompetitor(IEnumerable<Result> history, string competitor)
    {
        var bests = PersonalBests(history);
        var best = bests[competitor];
        return (best, 1 + bests.Values.Count(result => result.CompareScore(best) > 0));
    }

    public static IEnumerable<(Result Result, int Rank)> Rank(IEnumerable<Result> history)
    {
        var ordered = PersonalBests(history).Values.ToArray();
        Array.Sort(ordered, Compare);
        var rank = 0;
        for (var i = 0; i < ordered.Length; i++)
        {
            if (i == 0 || ordered[i].CompareScore(ordered[i - 1]) != 0)
            {
                rank = i + 1;
            }
            yield return (ordered[i], rank);
        }
    }

    internal static int Compare(Result left, Result right)
    {
        var score = right.CompareScore(left);
        return score != 0 ? score : left.Id.CompareTo(right.Id);
    }
}
