# Notes for agents and new contributors

Read [README.md](README.md) for what this is and [docs/architecture.md](docs/architecture.md)
before changing the engine. This file covers how to work in the repo.

## Commands

```
dotnet build -c Release
dotnet test -c Release
dotnet run -c Release --project src/SemiSync -- list
```

Needs the .NET 10 SDK on Windows. On some machines `dotnet` is not on the search path of a
non-interactive shell; it is normally at `C:\Program Files\dotnet\dotnet.exe`. The same goes for
`gh` at `C:\Program Files\GitHub CLI\gh.exe`. Check the full path before concluding a tool is
missing.

The build output is locked while `semisync` is running. Stop any running instance before building.

## Layout

- `src/SemiSync/Core`: the algorithm. No audio API, no real time; everything takes `now` as an
  argument. Keep it that way, because it is what makes the simulation tests possible.
- `src/SemiSync/Audio`: Windows audio (WASAPI through NAudio), one thread per device.
- `src/SemiSync/Routing`: which devices to offer and what to do for a given set of ticks. The
  decision is a pure function with tests.
- `src/SemiSync/Program.cs`, `Measurer.cs`: the command line and the microphone measurement loop.
- `src/SemiSync.Tray`: the tray application. `Router` applies decisions; `--dry-run` and
  `--snapshot file.png` let you check it without changing the user's audio or needing to see the screen.
  Without `--dry-run` it changes the Windows default output, so ask first.
- `tests/SemiSync.Tests`: simulation and unit tests for `Core`.
- `tools/make-tune.ps1`: writes a test tune to a WAV file. WAV and CSV files are git-ignored.

## What you can and cannot verify

You cannot hear. Do not report that something "sounds" right.

| Claim | How to check it |
|---|---|
| The controller is stable | `dotnet test`; the simulation runs mismatched clocks |
| A device plays without trouble | `run --log`: `underruns` and `resyncs` stay flat, `err` stays under about a millisecond |
| Outputs are aligned | `run --measure` and compare the latencies the microphone reports |
| It sounds good | Only a person can say. Ask |

The status lines and `--log` describe the PC side only. A mismatch can arise inside a Bluetooth
speaker and be invisible there; a listener once heard two speakers go out of sync while the log
showed them within 5 ms. If the microphone is not measuring, say that you are looking at buffers,
not listening.

Use `--silent` to exercise real devices without making noise, and `--seconds` so runs end by
themselves. Redirect output to a file for long runs, and read the file rather than polling.

## Hardware testing

- **Warn before making sound.** The measurement mode plays a chirp every second and a steady low
  tone, on the user's speakers. Say so first, and say how long.
- **Exclusive devices.** A device held exclusively by another program fails with `0x8889000A`.
  Voicemeeter holds its hardware outputs this way. Releasing them changes the user's working audio
  setup, so restore it afterwards and confirm that you did.
- **Bluetooth devices disappear.** Speakers power off, fall asleep or go out of range, giving
  `0x88890004`. That is usually not a bug. Check the Windows System event log for Bluetooth entries
  before blaming the code.
- **Bluetooth needs time.** A speaker's latency moves for several seconds after its stream starts.
  Do not judge the first ten seconds.
- **Do not load the CPU during a run** you are measuring. Compiling code while audio was playing is
  one suspected cause of the only stall seen so far.
- **Identical devices** share a name, with `2- ` prefixed to the second only while both are
  connected. The prefix is generated at run time and is not in the registry.

## Conventions

- Results go in [docs/results.md](docs/results.md) with the date, the duration and what was
  actually measured. Record failures and unexplained behaviour as carefully as successes. State what
  was not tested.
- A single short run is evidence, not proof. Say how long and how many times.
- Comments explain why, for a reader who knows C# but not audio. Match the existing style.
- New tuning values belong in `SyncSettings` with a comment saying what they trade off.
- Changes to `Core` need a test. Changes to `Audio` need a hardware run recorded in the results.
- Commit finished, verified work and push it.

## Where to start

[docs/roadmap.md](docs/roadmap.md) lists the next steps. The most useful ones that need no new
design are a long run, and reproducing the bad start with two Bluetooth outputs.
