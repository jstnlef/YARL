# SQLite standings benchmark

Measure the cost of reconstructing standings from submission history before changing how YARL stores scores. This experiment uses disposable databases with synthetic accounts and assessments. It needs no running service or replay files.

## Reproduce

From this directory, publish for the platform being measured. Keep the native SQLite library in the publish directory.

```sh
dotnet publish -c Release -r osx-arm64 -p:PublishAot=true -o bin/native
bin/native/YARL.StandingsBenchmarks > /tmp/standings.csv
bin/native/YARL.StandingsBenchmarks --reads > /tmp/standings-reads.csv
bin/native/YARL.StandingsBenchmarks --compare-index > /tmp/standings-index.csv
bin/native/YARL.StandingsBenchmarks --compare-writes > /tmp/standings-writes.csv
```

The baseline and read comparison report elapsed milliseconds and mean managed bytes allocated on the calling thread. Each operation gets five warmups followed by 100 timed samples. The timings include opening and closing the database through the store. They exclude authentication, hashing, replay simulation, HTTP and response serialization. SQLite runs in WAL mode on local disk. These are warm reads with one process.

- Each fixture starts with the specified number of credited attempts **per board**. Solo competitors have one slot. Each band has two linked slots and a guest. The 100-board case interleaves attempts across songs.
- First and last page reads fetch 25 entries. The last page uses a cursor directly, without timing earlier pages. The retry looks up one recent submission that did not improve the personal best. The missing key measures the preflight check for a new request.
- Each timed write commits one new attempt for the same existing competitor and returns its standing. The history grows during measurement. Mixed runs start four readers and one writer together, with each worker reporting its own samples.
- The ranking control uses the seeded rows already loaded in memory. It computes personal bests and sorts them to get the first result. It excludes slot loading and gives a sense of how much time the comparison and ordering logic can explain.

The default run uses YARL’s covering index. Both comparison modes create the narrower baseline index only in temporary databases and check SQLite’s query plan for each index.

## Personal standings

`--reads` measures the first page on 100 songs with 1,000 credited attempts and 100 competitors per song. The same account has ten attempts on every song. The harness checks the number of personal bests and verifies a filtered rank against the public board. Account name lookup and response construction are outside the measurement.

YARL Phase 1 read implementation on top of `dccf399`, YARG.Core `442015c7`, .NET 11.0.1 Native AOT with server GC, SQLite 3.53.4, Apple M4 Pro. Times in milliseconds for 100 samples.

| Fixture | Read | Median | p95 |
| --- | --- | ---: | ---: |
| Solo | Song board | 0.73 | 1.10 |
| Solo | Personal, one song | 0.88 | 1.19 |
| Solo | Personal, all songs | 10.30 | 10.85 |
| Band | Song board | 0.78 | 1.07 |
| Band | Personal, one song | 0.90 | 1.13 |
| Band | Personal, all songs | 11.80 | 12.73 |

A full personal page in this fixture needs ranks from 25 boards. These numbers leave room to test real traffic before considering stored rank summaries.

## Pilot baseline (narrow index)

YARL `b634e39a`, YARG.Core `442015c7`, .NET 11.0.1 Native AOT with server GC, SQLite 3.53.4, Apple M4 Pro, 48 GiB, macOS 26.6.2. Treat the board sizes as scenarios. Live traffic and the distribution of attempts across songs are unknown.

Median time in milliseconds for ten attempts per competitor, with one board per database. Values below are from the second baseline run.

| Board | Attempts | First page | First page p95 | Last page | New submission | Retry | Ranking only |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Solo | 1,000 | 0.76 | 0.89 | 0.74 | 1.04 | 0.74 | 0.03 |
| Band | 1,000 | 0.85 | 1.44 | 0.82 | 1.11 | 0.78 | 0.04 |
| Solo | 10,000 | 4.45 | 6.00 | 4.46 | 4.88 | 4.65 | 0.32 |
| Band | 10,000 | 4.97 | 6.43 | 5.02 | 5.30 | 4.91 | 0.46 |
| Solo | 100,000 | 43.62 | 48.87 | 43.86 | 43.67 | 42.84 | 4.03 |
| Band | 100,000 | 49.33 | 55.05 | 48.90 | 48.79 | 48.37 | 5.42 |

At 10,000 attempts with four readers and one writer, per-worker medians were 7.1–8.7 ms across both board types. With 100,000 attempts, first-page reads allocated about 12 MB for solo and 20 MB for band. A retry for a recent result also has to reconstruct almost the whole board. The in-memory control and comparison below suggest that reading the history is the first place to look for improvements.

## Index experiment

The optional run measures the same first page before and after replacing the partial history index in each temporary database. The wider index includes the competitor, score, reference and rejection columns. The harness checks that SQLite selected a covering index and that the page contains the same entry IDs. The original index is measured first. These runs are independent of the baseline above.

| Attempts per board | Boards | Solo median, original → wider | Band median, original → wider |
| ---: | ---: | ---: | ---: |
| 1,000 | 100 | 1.44 → 0.69 ms | 1.51 → 0.78 ms |
| 10,000 | 1 | 4.52 → 3.78 ms | 5.04 → 4.35 ms |
| 100,000 | 1 | 43.73 → 36.77 ms | 49.28 → 42.34 ms |

The wider index saved the most proportionally when songs were interleaved. At 100,000 attempts on one board, database files grew by 4.1% for solo and 9.2% for band. Managed allocations barely changed. Both indexes still return every credited attempt up to the snapshot.

## Write comparison

The wider index cost 0.6–1.9 µs per median transaction. It reduced the median time to commit and return a standing in every scenario. The largest improvement came with ten interleaved boards, where each receipt has to read about 10,000 attempts scattered across a larger history.

Three runs on the pilot machine. Each cell compares the original narrow index with the covering index now used by the pilot using the median of the three run medians. The database starts with **100,000 total submissions** spread evenly across the listed boards. Attempts per board increase during the test.

| Layout | Board | Transaction (µs) | Write with receipt (ms) | Extra WAL frames |
| --- | --- | ---: | ---: | ---: |
| 100 boards | Solo | 69.0 → 70.1 | 2.00 → 1.11 | 5.0% |
| 100 boards | Band | 73.4 → 75.3 | 1.99 → 1.13 | 7.7% |
| 10 boards | Solo | 67.0 → 68.5 | 12.06 → 4.53 | 4.3% |
| 10 boards | Band | 73.8 → 74.7 | 12.71 → 5.13 | 4.2% |
| One board | Solo | 64.4 → 65.0 | 46.09 → 38.60 | 2.5% |
| One board | Band | 70.2 → 71.1 | 51.80 → 45.31 | 3.7% |

The paired databases maintain their indexes from the first insert. The same requests go to each database in rotating song order, alternating which index goes first. Each attempt comes from an existing competitor and falls below their best. Each band has two linked players and one guest.

- `commit` times the store's immediate transaction through commit on an open connection, including duplicate detection, validation, submission and slot inserts. Each run has 100 warmups and 2,000 samples per index and scenario.
- `wal_frames` counts pages appended by a separate 1,000 transactions after truncating the WAL. Automatic checkpointing is off only for that count. This measures logical WAL traffic, not physical disk writes.
- `record` times the complete store call including opening and closing the connection, the write and the rank receipt. Each run has six warmups and 100 samples. The harness compares receipts and checks final submission counts. No concurrent readers, HTTP, authentication or replay simulation are included.

Database files after the paired writes were 6.4–6.8% larger for solo and 11.2–12.0% larger for bands. This differs from the earlier read experiment because it maintained the indexes during ingestion instead of rebuilding the wider index after seeding.

### Slow commits

High percentiles varied between runs. In one 100-board solo run the covering index averaged 206 µs versus 102 µs for the original even though the medians were only 73 and 72 µs. The runs support a conclusion about typical latency. They do not establish a worst-case bound.

A separate diagnostic used two fresh copies of each seeded database and 5,000 timed transactions per index after 100 warmups. With one solo board, disabling automatic checkpoints for the timed window reduced the covering index's p99 from 460 to 212 µs while its median rose from 65 to 95 µs. With 100 solo boards, p99 remained above 2 ms for both indexes even with automatic checkpoints disabled. These measurements exclude deferred checkpoint work and always ran the default settings first. Keep the default checkpoint policy for now.
