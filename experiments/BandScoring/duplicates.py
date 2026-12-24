"""Paired comparisons for BAND_DUPLICATES=1. Drop incomplete and nonzero-miss charts."""
import csv
import sys
from collections import defaultdict
from statistics import median

charts = defaultdict(dict)
with open(sys.argv[1], newline="") as stream:
    for row in csv.DictReader(stream):
        key = row["lineup"], row["scenario"]
        chart = charts[row["song"]]
        assert key not in chart
        chart[key] = row

lineups = "G B D GG BB DD GB BG GD BD GGG BBB DDD GBD GGB GBB GGGG BBBB DDDD GGBB GGBD GBBD GBDD".split()
scenarios = "Expert Hard OneEasy Delayed OneDelayed".split()
required = {(l, s) for l in lineups for s in scenarios}
full = [c for c in charts.values() if c.keys() == required]
clean = [c for c in full if all(int(r["misses"]) == 0 for r in c.values())]
print(len(charts), "charts with results,", len(full), "complete,", len(clean), "clean")
if not clean:
    sys.exit("No complete charts")


def pct(chart, lineup, scenario):
    row = chart[lineup, scenario]
    return 100 * int(row["score"]) / int(row["reference"])


print("lineup,raw_vs_solos,bonus_share_pct,unisons,hard,one_easy,delayed,one_delayed,delayed_above_100_pct")
for lineup in lineups:
    raw, share, unisons = [], [], []
    for chart in clean:
        ref = chart[lineup, "Expert"]
        total = int(ref["score"])
        raw.append(total / sum(int(chart[p, "Expert"]["score"]) for p in lineup))
        share.append(100 * int(ref["bonus"]) / total)
        unisons.append(int(ref["unisons"]))
    values = [[pct(c, lineup, s) for c in clean] for s in scenarios[1:]]
    print(lineup, *(round(median(v), 3) for v in [raw, share, unisons, *values]),
          round(100 * sum(x > 100 for x in values[2]) / len(clean), 2), sep=",")

# Match the part mix and player count by averaging the all-same alternatives.
# This distinguishes synchronization effects from guitar vs bass chart difficulty.
for mixed in ["GB", "GBD", "GGBB", "GGBD"]:
    for scenario in ["Hard", "Delayed"]:
        diffs = [sum(pct(c, p * len(mixed), scenario) for p in mixed) / len(mixed)
                 - pct(c, mixed, scenario) for c in clean]
        print(mixed, scenario, "same-part average minus mixed (pp), median",
              round(median(diffs), 3), "positive", sum(x > 1e-8 for x in diffs))

# Try both activation choices independently for each player. Reversing GB
# makes OneDelayed apply to bass. Same-part duos are symmetric.
from statistics import quantiles

def best(c, lineup):
    choices = [pct(c, lineup, s) for s in ("Expert", "Delayed", "OneDelayed")]
    if lineup == "GB":
        choices.append(pct(c, "BG", "OneDelayed"))
    return max(choices)


for scenario in ("Expert", "Hard", "Delayed"):
    print("GB/BG order differences", scenario, sum(
        c["GB", scenario]["score"] != c["BG", scenario]["score"] for c in clean))
for lineup in ("GG", "BB", "GB"):
    values = [best(c, lineup) for c in clean]
    print(lineup, "best of tested timings, above 100", sum(x > 100 for x in values),
          "above 105", sum(x > 105 for x in values), "median", round(median(values), 3),
          "mean", round(sum(values) / len(values), 3))
    if len(values) > 1:
        print("p95", round(quantiles(values, n=20, method="inclusive")[-1], 3))
for part in "GBD":
    for size in (2, 3, 4):
        print(part * size, "unison count differs from solo", sum(
            c[part * size, "Expert"]["unisons"] != c[part, "Expert"]["unisons"] for c in clean))
