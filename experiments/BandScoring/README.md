# Band scoring experiment

These results follow the revisions tested at the time. See the [final Phase 0 comparison](../../docs/phase-0.md) for the full library after the timing, unison, vocal and keyboard fixes.

This standalone .NET 11 console project uses the sibling YARG.Core checkout. It has no connection to live standings. Run from this directory with a local MIDI fixture or song directories supported by Core's scanner.

```sh
dotnet build -c Release
dotnet bin/Release/net11.0/BandScoring.dll "../../../YARG.Core/YARG.Core.UnitTests/Engine/Test Charts/drawntotheflame.mid" > fixture.csv
python3 summarize.py fixture.csv
dotnet bin/Release/net11.0/BandScoring.dll "/path/to/songs" > scores.csv
BAND_FPS=120 dotnet bin/Release/net11.0/BandScoring.dll "/path/to/songs" > alternate.csv
python3 summarize.py scores.csv alternate.csv
```

The scanner deduplicates by chart hash. A missing or empty required part skips that case. Missing Expert skips the lineup. A run with missed notes fails the summary check. The summary also checks both denominators and matches chart, lineup and scenario across files.

## Method

Each lineup uses new Core engines and cloned notes, Default presets, 100% speed, No Fail and a fixed 60 Hz update loop. G and B are five-fret guitar and bass. D is four-lane drums with rightmost-note activation. Star thresholds use the Unity player constants. Sum TotalScore and BandBonusScore across all players, including shared scoring. Divide that same total by either

- **C** — the all-Expert lineup's five-star cutoff from EngineManager.GetStarScoreCutoffs, index 4.
- **D** — the all-Expert lineup's score using Core bots with their usual activation behavior.

Report both as uncapped percentages. Delayed holds guitar and bass Star Power until full while drums retain their usual activations. EasyDrums adds an Easy drummer to Expert guitar and bass. Every other scenario uses one difficulty across the whole band.

## Pilot results

YARG.Core cc706de3, 156 distinct charts from local Rock Band 1 and Guitar Hero Warriors of Rock packs, 621 Expert lineup references, 3,260 simulated performances. The matched comparison uses the 155 songs with all four lineups (GB, GD, BD, GBD). For each song and scenario, divide the largest normalized score by the smallest and subtract one. Report the median of these relative gaps. This avoids comparing the two methods' different percentage scales directly.

| Scenario | C median gap | D median gap |
| --- | ---: | ---: |
| Expert with delayed activations | 9.72% | 5.90% |
| Hard | 12.83% | 7.92% |
| Medium | 19.41% | 15.52% |
| Easy | 26.32% | 23.66% |

The default Expert run scores 100% under D by construction, so it is excluded from the comparison above. Delayed activations beat that reference in 136 of 621 cases. Across all lineups the median D score was 83.45% for Hard, 61.13% for Medium and 40.53% for Easy. Within a lineup both formulas preserve raw score order.

Adding Easy drums reduced the normalized score in 153 of 155 songs under C (median change −21.39%) and all 155 under D (−22.71%). This is a substantial incentive to leave a less experienced player out. Both formulas keep different linked rosters' personal bests separate.

A repeat at 60 Hz produced byte-identical CSV output. At 120 Hz, 532 of 621 reference totals changed by up to 2.13% relative to the 120 Hz value. Pin the simulation rate, engine revision, presets, activation policy, chart revision and lineup when building a reference catalog. Store the raw integer numerator and denominator. Never recalculate historical ranks against a changed reference silently.

D is the stronger candidate for further tests. The results measure lineup spread for specific bot strategies. They do not establish fairness for human play or isolate band size from instrument selection. Test official charts, real player inputs, vocals and four-player bands before adopting a ranking policy.

## Rerun with the Star Power fixes

Core `f0e2364e` from [PR #535](https://github.com/YARC-Official/YARG.Core/pull/535), engine version 10. The same two packs produced the same 3,260 cases at each rate, with zero missed notes. A second 60 Hz run was byte-identical. Unpatched Core `d80ae48f` reproduced the original 60 and 120 Hz CSVs byte for byte, despite the pilot using a different MIDI library version.

At 60 Hz, the median relative gap between the highest and lowest lineup on each of the 155 matched charts remained smaller with D. The final column counts songs where D narrowed the gap compared with C.

| Scenario | C gap | D gap | D narrower |
| --- | ---: | ---: | ---: |
| Expert with delayed activations | 9.72% | 5.85% | 118/155 |
| Hard | 12.70% | 7.97% | 123/155 |
| Medium | 19.67% | 15.69% | 105/155 |
| Easy | 26.42% | 24.00% | 91/155 |

The same ordering held at 30, 120 and 144 Hz. Median D scores across all 621 lineups at 60 Hz were 83.41% on Hard, 61.04% on Medium and 40.46% on Easy. Delayed activation beat the default Expert reference in 149 cases. Adding Easy drums to Expert guitar and bass lowered scores under C on 153/155 charts (median −21.28%) and under D on 155/155 (median −22.60%).

### Reference stability

Compare raw scores because the default Expert run always divides by itself under D. At 60 versus 120 Hz, changed Expert totals fell from 532/621 to 26/621. The largest absolute difference relative to the 120 Hz total fell from 2.127% to 0.147%.

Across all four rates, 82/621 references varied on 27/156 songs. The widest spread was 0.303% (maximum divided by minimum, minus one). On Blind Melon's *Tones of Home* (`4FFC25483AB845B6116FAD2D643016B6AD62EF12`), Expert guitar and drums scored 946,646 at 30, 60 and 120 Hz and 943,790 at 144 Hz. Guitar sustain points fell from 24,932 to 22,076, accounting for the full difference. The shared bonus was 133,588 at both 60 and 144 Hz. This identifies a scoring component, not the underlying cause.

The experimental delayed bot still checks for a full meter during bot updates. Its raw totals varied in 477/621 cases across the four rates. Keep those results separate from the default references. These simulations alone cannot establish whether the discrepancies affect human play.

Continue evaluating D with a pinned reference catalog. Investigate the remaining sustain differences before relying on cross-rate reproducibility. The mixed-difficulty penalty remains a separate policy question.

To repeat from the experiment directory, pass both song folders to each invocation in the same order.

```sh
for fps in 30 60 120 144; do
    BAND_FPS=$fps dotnet bin/Release/net11.0/BandScoring.dll "/path/to/pack1" "/path/to/pack2" > "$fps.csv"
done
python3 summarize.py 60.csv 120.csv 30.csv 144.csv
```

## Duplicate instruments

Run the paired comparison with the sibling Core checkout. The optional limit selects the first N distinct hashes in ordinal order before filtering. Omit it to process every chart.

```sh
dotnet build -c Release
BAND_DUPLICATES=1 BAND_LIMIT=1024 BAND_FPS=60 dotnet bin/Release/net11.0/BandScoring.dll "/path/to/songs" > duplicates.csv
python3 duplicates.py duplicates.csv
```

Each chart has up to 23 ordered lineups and five cases per lineup. The summary requires every case on the same chart and zero reported misses. Expert and Hard use the indicated difficulty for every player. OneEasy puts the first slot on Easy and leaves everyone else on Expert. Delayed holds all fret players until full Star Power. OneDelayed holds only the first slot. Drums always use the default activation. Reversing GB to BG lets the bass player delay alone. The timing variants depend on frame cadence, so compare them at a fixed rate.

Raw lift divides the Expert band total by the sum of the same players’ solo Expert scores. Bonus share is the percentage of that band total attributed to band bonuses. Unisons count successful events, not recipients. The normalized columns use the Expert reference for the exact lineup including repeats. A reference compared with itself always scores 100%. The Hard and timing cases test how that normalization behaves away from the reference.

For the duo timing comparison, take the highest normalized result per chart from standard, both delayed and either player delayed. Identical slots are interchangeable. This measures the available gain from a small set of activation strategies. It does not estimate optimal paths, human coordination, missed notes or all possible instruments.

### Duplicate pilot results

Core `f4b7976f`, 60 Hz. The fresh scan returned 5,577 distinct hashes and flagged 87 files. Of the first 1,024 hashes, 983 supplied all 115 cases with zero reported misses. This sample favors charts with all three instruments across difficulties. It uses bots with no intentional note errors.

| Duo | Median Expert band bonus share | Best tested timing above 100% | Above 105% | Mean best score |
| --- | ---: | ---: | ---: | ---: |
| GG | 28.43% | 301 | 126 | 101.78% |
| BB | 29.15% | 288 | 103 | 101.62% |
| GB | 26.87% | 195 | 55 | 100.76% |

Repeating the same part two to four times never changed the successful unison event count compared with its solo run. GB and BG totals matched on Expert, Hard and both delayed. For each chart, averaging GG and BB normalized Hard results and subtracting GB gave a median difference of +0.16 percentage points. The analogous four-player comparison against GGBB gave +0.18 points.

A second pass on the first 256 hashes had 250 comparable duo charts. Expert references matched at 60 and 144 Hz. GG and BB beat 100% on 75 and 78 charts respectively at each rate. GB beat it on 45 at 60 Hz and 46 at 144 Hz. Treat delayed activations as a sensitivity test. The advantage over the default bot depends on the tested paths.

## 32-player stress test

Build Release as above. The stress mode tests all-guitar, all-bass, all-drums and 11 guitar / 11 bass / 10 drum slots in both forward and reverse order. It skips unavailable parts. The scale option tests guitar-only bands of 4, 8, 16, 24 and 28–32 players. Stress runs use standard Expert bots, 64-bit aggregation of individual Core results and an explicit unchecked 32-bit projection for comparison. No real replay is required.

```sh
python3 stress_chart.py > /tmp/stress.chart
BAND_STRESS=1 BAND_SCALE=1 dotnet bin/Release/net11.0/BandScoring.dll /tmp/stress.chart
for fps in 30 60 120 144; do
  BAND_STRESS=1 BAND_FPS=$fps dotnet bin/Release/net11.0/BandScoring.dll "/path/to/songs" > "stress-$fps.csv"
done
```

Core f4b7976f, .NET 11 Release. A local scan selected the first 32 hashes with all three Expert parts from an earlier solo sweep, plus The Odyssey, 7empest (2x Bass Pedal) and Senjutsu (Full Album). The album supported guitar only. All 171 ordered cases had the same score at all four rates and zero misses. The Odyssey (C60A15167064A8B569333A178AEDFAECC7ADEEE5) scored 1,260,269,150 guitar-first and 1,260,413,342 drums-first. The three-player GBD, BGD and DBG totals were 12,497,172, 12,498,572 and 12,498,548 at 60 Hz. This finding led to the unison grouping correction in Core `fc74315f`.

On the first 32 charts, 160 runs at 60 Hz had median setup and simulation time 63 ms and median cumulative managed allocations 53 MiB on the test Mac. These measurements include track cloning, exclude loading the chart and do not cover replay parsing or Unity rendering. Peak resident memory measured separately with macOS time across all rates was 162 MiB for one ordinary chart and 322 MiB for the full album.

The album reached 1,987,477,248 points. The synthetic 12,500-note fixture reached 2,125,298,350 at 29 players, 2,273,140,500 at 30 and 2,583,736,000 at 32. The last total projects to −1,711,231,296 as a signed 32-bit integer. This is an aggregate overflow test. Individual score and star cutoff fields still use Core’s existing types.
