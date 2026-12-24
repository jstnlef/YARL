# Official chart catalog

Import each release on a trusted build machine. The [launcher index](https://releases.yarg.in/profiles/) lists the setlist profiles. The [main setlist profile](https://releases.yarg.in/profiles/8474d8ad-15bd-492c-927b-003940100fa1/) supplies the profile UUID, embedded release UUID and tag, and the artist and title of each song. It contains no chart hashes. An artist and title match only checks completeness. **Only use chart exports supplied by the trusted release pipeline.** Never point the importer at an untrusted player library.

## Prepare a release

Save the matching launcher profile JSON and export the unpacked song folders from that same release before distribution packaging. Each folder needs a `song.ini` and exactly one of `notes.mid`, `notes.midi` or `notes.chart`. Preserve the original bytes and parsing settings. No audio, installed launcher, Unity session recorder or network connection is needed during import. The importer does not download or unpack distribution archives.

After [publishing YARL](replay-verification.md), run the following from its publish directory, replacing the input and output paths.

```sh
./YARL catalog inspect /exports/profile.json
./YARL catalog import /exports/profile.json yarg /exports/songs /catalog/official-2026-09-04-0
```

Confirm the family with the release team. Treat a mismatch as a reason to reconcile the export with its profile. Editing the INI to force a match would invalidate that comparison.

Protect the release directory and manifest together. Digests can reveal a changed chart or INI, but cannot establish who supplied them. Keep the INI even when the chart hash is unchanged because parser settings can affect the score.

## Activate and audit

Review the manifest against the previous release, including additions, removals, changed hashes and changed INI digests. Keep the reviewed manifest and release IDs with the deployment record. Deploy the directory read-only, outside any web root. Configure one active directory per profile.

```sh
export Leaderboards__OfficialSongCatalog__ReleaseDirectories__0=/catalog/official-2026-09-04-0
./YARL --urls http://127.0.0.1:5080
```

## First official rehearsal

Choose a known chart and a chart outside the release. Confirm the expected release identity and exclusion, then verify a fresh Unity recording against the imported chart. Compare the per-player points, shared bonuses and reference with the same Core revision. Retain the verified release identity with the results. Switch to the prior directory and restart to exercise rollback when a prior release is available. Confirm the previous identities return before switching back.
