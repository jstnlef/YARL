# Band timing reproduction

Historical diagnostic for the original timing failure. [Phase 0 findings](../../docs/phase-0.md) record the later results and their coverage limits.

Run from this directory with .NET 11 and the sibling YARG.Core checkout.

```sh
dotnet build -c Release
dotnet bin/Release/net11.0/Timing.dll "../../../YARG.Core/YARG.Core.UnitTests/Engine/Test Charts/drawntotheflame.mid"
dotnet bin/Release/net11.0/Timing.dll --split-only
```

The first diagnostic intentionally returns exit code 1 while any timing case fails. The optional MIDI argument adds a separate bot breakdown. The second invocation checks only the experimental schedule and should return 0.

The synthetic test uses non-bot engines, no calibration, one strum per player and no sustains. Two quarter-bar awards seed guitar with enough Star Power. The two events at 1.004 and 1.012 seconds fall in the same 60 Hz update and different 120 Hz updates. The bass note should receive a bonus only when activation occurs first.

At Core cc706de3, the regular schedule fails two cases at 60 Hz. Whichever player updates first can affect the other player's earlier state. EngineManager propagates the new multiplier immediately while processing players sequentially. Advancing everyone at each input boundary passes all eight split cases. This control does not cover automatic expiry, sustain ticks, unisons, simultaneous inputs or calibration. A production scheduler needs a common time axis, explicit ordering for ties and coverage of engine-generated events. Unity and replay validation both need the same semantics.

On the bundled MIDI, guitar-first bot totals increase by 64 from 60 to 120 Hz. Shared bonus increases by 48, personal Star Power by 31 and sustain score falls by 15. At 60 Hz, bass-first adds 2,200 entirely in band bonus. Disabling Star Power gives 707,053 in all four runs. These are separate bot measurements. They do not establish how frequently human performances are affected.
