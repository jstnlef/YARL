# Official chart catalog

Import each release on a trusted build machine. The [launcher index](https://releases.yarg.in/profiles/) lists the setlist profiles. The [main setlist profile](https://releases.yarg.in/profiles/8474d8ad-15bd-492c-927b-003940100fa1/) supplies the profile UUID, embedded release UUID and tag, and the artist and title of each song. It contains no chart hashes. An artist and title match only checks completeness. **Only use chart exports supplied by the trusted release pipeline.** Never point the importer at an untrusted player library.

## Prepare a release

Save the matching launcher profile JSON and export the unpacked song folders from that same release before distribution packaging. Each folder needs a `song.ini` and exactly one of `notes.mid`, `notes.midi` or `notes.chart`. Preserve the original bytes and parsing settings. No audio, installed launcher, Unity session recorder or network connection is needed during import. The importer does not download or unpack distribution archives.

After [publishing YARL](replay-verification.md), run the following from its publish directory, replacing the input and output paths.

```sh
./YARL catalog inspect /exports/profile.json
./YARL catalog import /exports/profile.json yarg /exports/songs /catalog/official-2026-09-04-0
```

The operator assigns the family (`yarg`, `yargdlc` or `yarn`). The INI source label never confers official status. Import requires a one-to-one artist and title match including spelling and case. Duplicate chart hashes, missing or ambiguous charts, invalid profiles and unparseable songs fail the whole import. A staging directory beside the destination is renamed after validation. Existing releases are never overwritten.

The directory contains the original profile, a sorted `catalog.json`, and a folder per Core song hash with only the chart and INI. Core computes the same chart identifier and uses the same parser settings as the game. SHA-256 digests also track byte changes to the profile, chart and INI. This catches parsing changes that do not change the song hash. Protect the release directory and its manifest from modification. Digests cannot authenticate their publisher.

## Activate and audit

Review the manifest against the previous release, including additions, removals, changed hashes and changed INI digests. Keep the reviewed manifest and release IDs with the deployment record. Deploy the directory read-only, outside any web root. Configure one active directory per profile.

```sh
export Leaderboards__OfficialSongCatalog__ReleaseDirectories__0=/catalog/official-2026-09-04-0
./YARL --urls http://127.0.0.1:5080
```

Use indices 1, 2 and so on for additional packs. Startup validates every release and rejects duplicate profiles or chart hashes across packs. The server checks chart and INI digests again when loading a replay's chart. Verify the expected release with `GET /songs/{songHash}/status`. Switch directory paths and restart to deploy or roll back. Releases do not backfill scores.
