# semisync

A prototype for playing what Windows is playing on several output devices at once, held in step.
It exists to test one idea before anything bigger is built on it.

## The idea

Every output device runs on its own clock. A mixer that feeds two devices from one stream has to
buffer the second one, and that buffer either creeps (the speakers drift apart) or hits its limits
(the audio turns choppy). Bluetooth makes both worse.

semisync gives every output its own reader into a shared buffer of the source audio, and a
"watcher" per output that:

1. measures that output's delay, from capture to the device's buffer, many times a second;
2. nudges the output's playback speed by a few parts per million to hold the delay at a target.

A delay that stays at its target cannot run empty or overflow, and cannot creep. One mechanism is
meant to remove both the choppiness and the drift. A per-output offset then lines up devices whose
hardware is slower than others (Bluetooth against wired speakers).

## Status

Prototype. Runs as a console app on Windows using the standard audio API; no driver of its own.

Verified so far:

- The controller holds delay within a fraction of a millisecond in simulation, across mismatched
  clocks and sample rates, with no run-outs (`tests/`).
- On real wired speakers it holds delay within about 0.2 ms with no underruns.
- The microphone measurement times a speaker's chirp with about 0.1 ms of spread (the microphone
  must be captured in raw mode, or Windows' echo cancellation removes the chirps).
- One Bluetooth speaker plus wired speakers (2026-12-30, one session of about two minutes each):
  no underruns on either; `--auto-offset` settled on delaying the wired speakers by about 234 ms,
  after which the microphone heard both within about 1 ms of each other.

- Two identical Bluetooth speakers together (2026-12-30, one six-minute run, no microphone
  correction): no underruns or resyncs; each speaker's arrival time wobbled about 1 ms; the gap
  between them stayed at 4.2 to 4.7 ms for five minutes, then about 3.5 ms in the last minute.
  No drift, so a fixed offset should cover it.

Observed along the way:

- An earlier two-minute run with the same two Bluetooth speakers started badly: for about 20 s both
  consumed audio slower than real time (rate correction pinned at its limit, five resyncs each),
  and arrival latency began near 720 ms and was still falling two minutes later. It did not happen
  in the six-minute run. Cause unknown; possibly the Bluetooth links had only just been released by
  another program. Startup with several Bluetooth outputs needs more testing, and the controller's
  integrator winds up badly when the rate limit is hit.

- The Bluetooth speaker took about 8 s after its stream started to settle (its latency rose by
  roughly 9 ms), then wandered in a sawtooth of about 1 ms. That happens inside the speaker and is
  not something the PC can correct.
- The speaker's amplifier mutes during silence, so the test signal carries a quiet steady tone.
- Voicemeeter opens its outputs exclusively; a device it holds cannot be opened here.

Not yet verified: runs longer than six minutes, start-up behaviour with several Bluetooth outputs, capturing
live audio from a device (the listening tests so far used a file and the test signal), and how it
sounds to a person. Those are the next experiments.

Known limits:

- It adds delay (100 ms by default, plus the device's own), and video players cannot see that delay,
  so lip sync is off. It suits audiobooks and music. Fixing this needs a virtual audio driver that
  reports its delay to Windows, which is the "bigger project" this prototype is meant to justify.
- It can only correct what the PC can observe. Latency changes inside a Bluetooth speaker are
  invisible except through the microphone measurement.

## Build and run

Needs the .NET 10 SDK.

```
dotnet build -c Release
dotnet test -c Release
dotnet run -c Release --project src/SemiSync -- list
```

Play the captured audio on every device whose name contains a pattern:

```
semisync run --source "Voicemeeter Input" --out "Hoverboard" --out "Realtek:180"
```

`--source` is the playback device to capture from (anything Windows plays into it is picked up).
`:180` delays that output by 180 ms. While running, `1`-`9` select an output, `+`/`-` change its
offset by 5 ms, `]`/`[` by 1 ms, and `q` quits.

Measure with the microphone instead of by ear:

```
semisync run --measure --out "Hoverboard" --out "Realtek" --seconds 120 --measure-log run.csv
semisync run --auto-offset --out "Hoverboard" --out "Realtek"
```

`--measure` replaces the source with one chirp per second; the outputs take turns playing it and
the microphone times each arrival. `--auto-offset` then delays the earlier outputs until all arrive
together. The reported latency includes the microphone's own delay, so compare outputs with each
other rather than reading the absolute number.

Play a WAV file on a loop instead of capturing a device (`tools/make-tune.ps1` writes a sample tune):

```
semisync run --file samples/tune.wav --out "Hoverboard" --out "Realtek:234"
```

`semisync --help` lists the tuning options (`--target`, `--kp`, `--ki`, `--max-ppm`, ...).

## Layout

- `src/SemiSync/Core` - the experiment itself, with no audio API dependencies:
  `SharedRing` (the buffer), `SourceClock` (smooth time base from bursty packets),
  `OutputChannel` (resampling reader plus the delay watcher), `SincTable`, `SyncSettings`.
- `src/SemiSync/Audio` - Windows audio: loopback capture, per-device render threads, the test
  signal source, the microphone listener, device hot-plug.
- `tests/SemiSync.Tests` - a simulated source and device with deliberately wrong clocks.
