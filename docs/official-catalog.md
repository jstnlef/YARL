# Preparing a catalog from an official setlist

This is the proposed release-team workflow. The [local rehearsal](../experiments/UnityValidation/README.md#phase-1-loopback-rehearsal) used synthetic charts. Testing with an official setlist requires the matching release export.

Import each release on a trusted build machine. The [launcher index](https://releases.yarg.in/profiles/) lists the setlist profiles. The [main setlist profile](https://releases.yarg.in/profiles/8474d8ad-15bd-492c-927b-003940100fa1/) supplies the profile UUID, embedded release UUID and tag, and the artist and title of each song. It contains no chart hashes. An artist and title match only checks completeness. **Only use chart exports supplied by the trusted release pipeline.** Never point the importer at an untrusted player library.

## Prepare a release

Save the matching launcher profile JSON and export the unpacked song folders from that same release before distribution packaging. Each folder needs a `song.ini` and exactly one of `notes.mid`, `notes.midi` or `notes.chart`. Preserve the original bytes and parsing settings. No audio, installed launcher, Unity session recorder or network connection is needed during import. The importer does not download or unpack distribution archives.

After [building YARL](local-pilot.md#build-the-service), run these commands from the publish directory. Substitute the paths for this release. The output directory must be new.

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

## Tracing a verification

Archive the original release directory with the validator build and ruleset. Compare the SHA-256 digest of the archived `catalog.json` with `catalogManifestSha256` from [local analysis](local-pilot.md#analyze-a-replay) or the manifest digest stored with a ranked decision. Then look up `songHash` in that manifest to recover the chart and INI digests. This identifies what the server used. A replay cannot establish which INI the player had installed. Development library scans omit the manifest digest.

An unrelated song update changes the manifest digest. Keep existing standings when the scoring inputs remain equivalent. For changed charts or settings, [review BTracks](btrack-audit.md) for the played parts and, for bands, the all-Expert reference lineup. A change in the reference alone can change the ranking.

Activate a different directory by restarting the provider. Leave the old directory read-only until outstanding requests finish. To roll back, reactivate the archived directory without regenerating its manifest.

## First official rehearsal

Choose a known chart and a chart outside the release. Confirm the expected release identity and exclusion, then verify a fresh Unity recording against the imported chart. Compare the per-player points, shared bonuses and reference with the same Core revision. Retain the verified release identity with the results. Switch to the prior directory and restart to exercise rollback when a prior release is available. Confirm the previous identities return before switching back.
