"""Compare paired performances across lineups. All percentages are uncapped."""
import csv
import sys
from collections import defaultdict
from statistics import median


def read(path):
    rows = {}
    with open(path, newline="") as stream:
        for row in csv.DictReader(stream):
            key = row["song"], row["lineup"], row["scenario"]
            assert key not in rows and int(row["misses"]) == 0, key
            for method, denominator in (("C", "fiveStars"), ("D", "reference")):
                ratio = int(row["score"]) * 100 / int(row[denominator])
                assert abs(ratio - float(row[method])) < 1e-6
            rows[key] = row
    return rows


rows = read(sys.argv[1])
print(len(rows), "performances on", len({key[0] for key in rows}), "charts")
for scenario in ("Expert", "Delayed", "Hard", "Medium", "Easy", "EasyDrums"):
    for method in ("C", "D"):
        groups = defaultdict(dict)
        values = []
        for (song, lineup, case), row in rows.items():
            if case == scenario:
                value = float(row[method])
                values.append(value)
                groups[song][lineup] = value
        if not values:
            continue
        print(scenario, method, len(values), "median %.2f" % median(values),
              "above 100", sum(v > 100 for v in values))
        full = [g for g in groups.values() if len(g) == 4]
        if full:
            spreads = [100 * (max(g.values()) / min(g.values()) - 1) for g in full]
            print(len(full), "matched charts, median best over worst %.2f%%" % median(spreads),
                  "medians", {k: round(median(g[k] for g in full), 2) for k in full[0]})
        if scenario == "EasyDrums":
            changes = [100 * (g["GBD"] / float(rows[s, "GB", "Expert"][method]) - 1)
                       for s, g in groups.items() if (s, "GB", "Expert") in rows]
            print(len(changes), "paired, lower", sum(x < 0 for x in changes),
                  "median change %.2f%%" % median(changes))

runs = [rows]
for path in sys.argv[2:]:
    other = read(path)
    runs.append(other)
    print("Comparing", sys.argv[1], "with", path)
    assert rows.keys() == other.keys()
    for field in ("reference", "score"):
        delta = [abs(int(row[field]) / int(other[key][field]) - 1) * 100
                 for key, row in rows.items() if field == "score" or key[2] == "Expert"]
        print(field, sum(x > 0 for x in delta), "changed of", len(delta),
              "max %.3f%%" % max(delta))

if len(runs) > 2:
    # Compare raw totals. D for a reference divided by itself is always 100%.
    for scenario in sorted({key[2] for key in rows}):
        changes = []
        for key in rows:
            if key[2] != scenario:
                continue
            scores = [int(run[key]["score"]) for run in runs]
            if len(set(scores)) > 1:
                changes.append((max(scores) / min(scores) - 1, key, scores))
        print(scenario, len(changes), "variable totals on",
              len({key[0] for _, key, _ in changes}), "charts")
        if changes:
            spread, key, scores = max(changes)
            print("Largest spread %.4f%%" % (100 * spread), key, scores)
