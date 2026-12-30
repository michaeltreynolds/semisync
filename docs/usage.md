# Using semisync

The examples call the program `semisync`. From a checkout that is
`dotnet run -c Release --project src/SemiSync --`, or the built file
`src/SemiSync/bin/Release/net10.0/semisync.exe`.

## The tray application

`semisync-tray` puts an icon by the clock and otherwise stays out of the way.

```
dotnet run -c Release --project src/SemiSync.Tray
```

- **With nothing ticked it does nothing.** Windows plays to its normal output.
- **When a Bluetooth playback device connects**, a small window lists the playback devices with a
  tick box beside each. Clicking the icon opens the same window. Ticks take effect at once and are
  remembered, so a ticked speaker is used again the next time it connects.
- **One ticked device connected:** that device becomes the Windows output directly. Nothing sits
  in between, so video stays in step.
- **Two or more:** the virtual device becomes the Windows output and the engine plays to all the
  ticked devices. This adds delay, so video will be out of step.
- **None of the ticked devices connected:** the Windows output is put back to what it was.
- **If the Windows output is changed some other way** while it is routing, for example from the
  taskbar or by casting to a TV, it stops and stands aside until a tick is changed or another
  Bluetooth device connects.

The **Delay** box beside each device holds that device back, in milliseconds, when several play
together. Wired devices start at 235 ms, which is roughly how far a Bluetooth speaker lags; adjust
it by ear or take the figure from a [microphone calibration](#by-microphone) with the command-line
tool.

The icon's menu has **Start with Windows** and **Open log**. Settings are kept in
`%APPDATA%\semisync\settings.json` and the log in `%LOCALAPPDATA%\semisync\tray.log`; once a
minute while routing to several devices the log records each one's error, correction, underruns and
resyncs.

Playing on several devices needs a virtual device to capture from: it looks for "Voicemeeter Input",
then "CABLE Input" (`SourcePatterns` in the settings file). Do not run it alongside another program
that routes audio to the same speakers. Voicemeeter in particular holds its output devices
exclusively, and the tray application will report that it could not open them.

For testing: `--dry-run` shows and logs what it would do without changing anything,
`--snapshot file.png` draws the device window to a picture and exits, `--devices file.txt` writes
what Windows reports about every playback device, and `--settings` and `--log` point it at other
files.

## Commands

### `semisync list`

Prints the active playback devices with their sample rate and channel count. The Windows default
output is marked with `*`. Use the names shown here for `--out` and `--source`.

### `semisync run`

Takes audio from a source and plays it on one or more outputs until stopped (`q`, Ctrl+C, or
`--seconds`).

```
semisync run --out <name>[:offsetMs] [--out ...] [options]
```

## Outputs

`--out <name>` selects every active playback device whose name contains `<name>`, ignoring case.
Give it more than once for different devices.

- `--out "Hoverboard"` matches every device with "Hoverboard" in its name.
- `--out "Realtek:240"` delays that output by 240 ms. The number after the last colon is the offset.
- When several `--out` patterns match one device, the first pattern given wins.

Devices are rescanned once a second. An output starts when a matching device appears and stops when
it disconnects, and its offset is remembered if it comes back. The source device is never used as
an output.

Windows gives two identical Bluetooth devices the same name with a `2- ` prefix on the second, for
example `Headphones (Hoverboard-HY)` and `Headphones (2- Hoverboard-HY)`. The prefix only exists
while both are connected. To give each its own offset, use patterns that tell them apart:
`--out "(Hoverboard-HY):4.4" --out "2- Hoverboard"`.

## Choosing a source

Exactly one source feeds all outputs.

| Option | Source |
|---|---|
| `--source <name>` | Loopback capture of a playback device: whatever Windows plays into it. Default `"Voicemeeter Input"`. |
| `--file <file.wav>` | A WAV file, looped. Good for listening tests. |
| `--test-signal` | One chirp per second, which the outputs take turns playing. Implied by `--measure`. |

For everyday use the source should be a **virtual playback device** set as the Windows default
output. Applications play into it, nothing is heard from it directly, and semisync carries the audio
to the real speakers. Capturing from a real device also works, but that device then plays the audio
itself, undelayed.

semisync does not include a virtual device. The one it has been tested with is the "Voicemeeter
Input" device installed by [Voicemeeter](https://voicemeeter.com/). Two things to know about it:

- Capture was tested with the Voicemeeter application running but with none of its hardware outputs
  assigned. It has not been tested with the application closed.
- Voicemeeter opens its hardware outputs exclusively. A device assigned to one of its outputs cannot
  be opened by semisync and fails with `0x8889000A`.

[VB-CABLE](https://vb-audio.com/Cable/) should work the same way and has not been tried.

## Calibration

Outputs differ in how long their hardware takes to make sound. Bluetooth speakers were about 235 ms
slower than wired ones in testing. The offsets correct for that.

### By microphone

```
semisync run --auto-offset --out "Hoverboard" --out "Realtek" --seconds 60
```

This plays a chirp once a second, with the outputs taking turns, and times each arrival with the
default recording device. Once every output has been heard three times it delays the earlier ones
to match the latest, and repeats. The final offsets are printed when it stops:

```
final: Speakers (Realtek(R) Audio)  offset +234.4 ms  underruns 0  resyncs 1
final: Headphones (Hoverboard-HY)  offset 0.0 ms  underruns 0  resyncs 0
```

Pass those numbers to a normal run: `--out "Realtek:234.4" --out "Hoverboard"`.

`--measure` does the same timing without changing any offsets. `--mic <name>` picks a different
microphone. `--measure-log <file.csv>` records every reading.

Notes:

- The reported latency includes the microphone's own delay. Compare outputs with each other; do not
  read the absolute number.
- A quiet steady tone plays under the chirps. Bluetooth speakers mute themselves during silence and
  would otherwise swallow the chirp.
- Readings marked "too faint, ignored" mean the microphone could not pick that speaker out. Move it
  closer or turn it up.
- The offset between two Bluetooth speakers changes from one connection to the next. Calibrate again
  after a speaker reconnects.
- Headphones cannot be calibrated this way, and do not need to be: each listener hears only one pair.

### By ear

While `run` is active in a terminal:

| Key | Action |
|---|---|
| `1`-`9` | Select an output (numbered as in the status lines) |
| `+` / `-` | Change its offset by 5 ms |
| `]` / `[` | Change its offset by 1 ms |
| `q` | Quit |

An output that sounds early needs a larger offset.

## Options

| Option | Default | Meaning |
|---|---|---|
| `--source <name>` | `Voicemeeter Input` | Playback device to capture from |
| `--file <file.wav>` | | Play a WAV file on a loop instead of capturing |
| `--out <name>[:ms]` | | Output device pattern and optional offset; repeatable |
| `--target <ms>` | 120 | Delay every output is held at |
| `--buffer <ms>` | 60 | Device buffer size |
| `--silent` | | Run everything but output silence |
| `--test-signal` | | Chirp source; outputs take turns |
| `--measure` | | Time each output's chirp by microphone |
| `--auto-offset` | | As `--measure`, and adjust offsets to match |
| `--mic <name>` | default recording device | Microphone for measuring |
| `--measure-log <file>` | | CSV of microphone readings |
| `--log <file>` | | CSV of per-output status, one row a second |
| `--seconds <n>` | | Stop after n seconds |
| `--kp`, `--ki` | 0.2, 0.01 | Controller gains |
| `--max-ppm` | 3000 | Largest speed correction |
| `--resync-ms` | 12 | Error beyond which it jumps instead of gliding |
| `--filter <s>` | 0.5 | Smoothing of the delay measurement |

`--target` must comfortably exceed `--buffer`, because part of the target is the audio queued in the
device. The defaults leave about 60 ms in the shared buffer.

## Reading the status lines

```
   74s  1 Speakers (Realtek(R) Audio)    locked  delay  333.7 ms  err  -0.26 ms  rate    -54 ppm  queued   20 ms  underruns 0  resyncs 0
```

| Field | Meaning |
|---|---|
| `locked` / `warmup` / `idle` | Holding the target; still measuring after start; source not delivering audio |
| `delay` | Measured delay from capture to the device. Equals target plus this output's offset when all is well |
| `err` | Delay minus what it should be. Normally within a millisecond |
| `rate` | Current speed correction. A steady non-zero value is that device's clock mismatch |
| `queued` | Audio waiting in the device buffer |
| `underruns` | Times the shared buffer had too little audio. Audible as a gap |
| `resyncs` | Times it jumped back to target. Audible as a click or skip |

Healthy playback shows `locked`, `err` under a millisecond, `rate` within a few hundred ppm, and
`underruns` and `resyncs` not increasing.

### Log files

`--log`: `seconds, output, delay_ms, error_ms, rate_ppm, padding_ms, underruns, resyncs, locked, source_idle`

`--measure-log`: `seconds, output, latency_ms, quality, offset_ms`. `quality` runs from 0 to 1;
readings below 0.25 are ignored.

## Recipes

Two Bluetooth speakers playing whatever Windows plays:

```
semisync run --source "Voicemeeter Input" --out "Hoverboard-HY)"
```

A Bluetooth speaker and the PC's speakers, with the PC held back to match:

```
semisync run --source "Voicemeeter Input" --out "Hoverboard" --out "Realtek:237"
```

Check that a set of outputs stays together for five minutes, without being heard:

```
semisync run --measure --out "Hoverboard-HY)" --seconds 300 --measure-log run.csv
```

## Troubleshooting

| Symptom | Likely cause |
|---|---|
| `could not start <device>: 0x8889000A` | Another program holds the device exclusively. Voicemeeter does this with its hardware outputs |
| `stopped: <device> (0x88890004)` | The device disconnected. Bluetooth speakers that power themselves off cause this |
| `waiting for a matching output device...` | No active device name contains any `--out` pattern. Check `semisync list` |
| `No active playback device matches source` | The `--source` device is absent or disabled |
| Stays `idle` | Nothing is arriving from the source |
| Microphone hears nothing, or readings scatter | Speaker too quiet or far away, or the microphone is not in raw mode (the start-up line says `raw` or `processed`) |
| Outputs sound apart although `err` is near zero | The mismatch is inside the speakers. Calibrate again |
| `resyncs` keeps climbing | Something is stalling playback: heavy CPU load or a poor Bluetooth link |
