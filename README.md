# semisync

Play what Windows is playing on several output devices at once, held in step: two Bluetooth
speakers, Bluetooth plus wired speakers, or all of them together.

semisync is a working prototype, free and open source under the [MIT licence](LICENSE). It is a
command-line tool for Windows, plus a small tray application. It uses the standard audio API and
needs no driver of its own.

## Why it exists

Every output device runs on its own clock. Software that feeds two devices from one stream has to
buffer the second one, and that buffer either creeps, so the speakers drift apart, or hits its
limits, so the audio turns choppy. Bluetooth makes both worse, and adds a fixed delay of a quarter
of a second compared with wired speakers.

semisync gives every output its own reader into a shared buffer of the source audio, and a
"watcher" per output that:

1. measures that output's delay, from capture to the device's buffer, about a hundred times a second;
2. adjusts that output's playback speed by a few parts per million to hold the delay at a target.

A delay that stays at its target cannot run empty or overflow, and cannot creep, so one mechanism
removes both the choppiness and the drift. A per-output offset then lines up devices whose hardware
is slower than others, and a microphone measurement can set those offsets automatically.

## Status

It works in short tests on one machine. On 2026-12-30, with two identical Bluetooth speakers and a
PC's built-in wired speakers:

| Setup | Result |
|---|---|
| Bluetooth + wired | In sync by ear; within about 1 ms by microphone |
| Two Bluetooth speakers | In sync by ear; no drift over six minutes |
| Two Bluetooth + wired | No underruns; within about 1.5 ms by microphone |
| Live audiobook, Bluetooth + wired | Five minutes, no underruns or resyncs, in sync by ear |

There is also a tray application with a device checklist. It builds and makes the right routing
decisions in a dry run, but it has **not yet been used to play audio**; see
[docs/usage.md](docs/usage.md#the-tray-application).

The longest run so far is about six minutes, on one set of hardware. [docs/results.md](docs/results.md)
has every run, including the ones that went wrong.

## Limits

- **It adds delay**, 120 ms by default on top of each device's own. Video players cannot see that
  delay, so lip sync is off. It suits audiobooks, podcasts and music.
- **It needs something to capture from.** In practice that is a virtual playback device set as the
  Windows default output. See [docs/usage.md](docs/usage.md#choosing-a-source).
- **It only corrects what the PC can observe.** Changes inside a Bluetooth speaker are invisible
  except through the microphone measurement, which needs a test signal and cannot run during real
  audio.
- **There is no installer and no user interface.** You start it from a terminal and it runs until
  stopped.

## Quick start

Requires Windows 10 or 11 and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```
dotnet build -c Release
dotnet test -c Release
dotnet run -c Release --project src/SemiSync -- list
```

`list` shows the playback devices. To play a test tune on two of them, held together:

```
powershell -File tools/make-tune.ps1 -Path samples/tune.wav
dotnet run -c Release --project src/SemiSync -- run --file samples/tune.wav --out "Speakers" --out "Headphones"
```

Each `--out` is part of a device name; every active device whose name contains it is used. To line
the outputs up by microphone instead of by ear:

```
dotnet run -c Release --project src/SemiSync -- run --auto-offset --out "Speakers" --out "Headphones" --seconds 60
```

## Documentation

- [docs/usage.md](docs/usage.md): every command and option, choosing a source, calibration, recipes
  and troubleshooting.
- [docs/architecture.md](docs/architecture.md): how it works, in enough detail to change it.
- [docs/results.md](docs/results.md): what has been measured, and what has not.
- [docs/roadmap.md](docs/roadmap.md): where this is meant to go.
- [AGENTS.md](AGENTS.md): working notes for AI coding agents and new contributors.

## Licence

[MIT](LICENSE). Depends on [NAudio](https://github.com/naudio/NAudio), also MIT.
