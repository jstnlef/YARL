# Pilot version policy

YARL accepts **replay 22, engine 11 and scoring chart v1**. Build the game and the verifier against the same [Core revision](local-pilot.md#build-the-service). The pilot uses disposable data and excludes historical backfill.

## Client behavior

Use the provider’s [discovery response](provider-api.md#connect-to-a-provider) to guide uploads. A player can still browse standings when a recording is incompatible. Keep rejected recordings local and preserve the original replay and scoring chart.

The server checks the versions in the replay before simulation. The advertised versions, build identifiers and catalog digest stay out of board keys. An identical retry returns the original decision.

## Checking a Core update

1. Run [fresh Unity recordings against Native AOT](../experiments/UnityValidation/README.md). Check each player’s points and shared bonus, the full band total, eligibility and the exact Expert reference. Count missing references separately.
2. For chart or parser changes, [check BTrack coverage](btrack-audit.md) for the played parts and every Expert reference part, including duplicates. Regenerate the catalog manifest if the scoring chart bytes change.
3. Record the YARL and Core revisions with the results. Scoring can change even when the engine number stays fixed.
