# Results

Everything here comes from one day of testing, 2026-12-30, on one machine: a Dell all-in-one PC
running Windows 11 with an Intel Bluetooth adapter, its built-in Realtek speakers and microphone,
and two identical Bluetooth speakers (the kind built into hoverboards, named "Hoverboard-HY").
Treat it as evidence that the idea works, not as proof that it is robust.

"By microphone" means the `--measure` method described in [architecture.md](architecture.md). Its
latency figures include the microphone's own delay; only differences between outputs are meaningful.

## Summary

| Setup | Duration | Underruns | Outcome |
|---|---|---|---|
| Wired speakers alone | 25 s | 0 | Delay held within 0.2 ms |
| One Bluetooth speaker | 30 s | 0 | Settled after 8 s, then within about 1 ms |
| Bluetooth + wired, test signal | 110 s | 0 | Within about 1 ms after auto-offset (+234 ms on wired) |
| Bluetooth + wired, music file | 75 s | 0 | Listener could not tell the speakers apart |
| Two Bluetooth, test signal, uncorrected | 6 min | 0 | Steady 4.5 ms gap, no drift |
| Two Bluetooth, music file | 2 min | 0 | In sync by ear |
| Two Bluetooth + wired, music file | 2 min | 0 | Within about 1.5 ms by microphone |
| Two Bluetooth, live audiobook | 8 min planned | 0 | One stall at 28 s, audible; see below |
| Bluetooth + wired, live audiobook, after fixes | 5 min | 0 | No resyncs, within about 1 ms, in sync by ear |

## Simulation

Nine tests pass. The simulated source and device differ by up to 320 ppm, across 48 kHz and
44.1 kHz in both directions, with 3 ms of callback jitter. Delay holds within 0.5 ms with no
underruns or resyncs, and the learned correction matches the true mismatch within 25 ppm.

## Wired speakers

Delay held within about 0.2 ms. The microphone timed 19 chirps at 185.85 ms with a spread of
0.13 ms, which is the measurement's own precision.

## One Bluetooth speaker

Arrival latency rose from 412.7 to 421.3 ms over the first 8 seconds after the stream started, then
stayed between about 421 and 422 ms in a sawtooth of roughly 1 ms with a period of several seconds.
The PC-side delay was flat throughout, so both effects are inside the speaker or the Bluetooth
link. The speaker is about 235 ms slower than the wired speakers.

## Bluetooth and wired speakers together

This is the combination that was choppy in the mixer this project set out to replace.

`--auto-offset` delayed the wired speakers by 228.5 ms, then settled between 233.8 and 234.8 ms
over six adjustments. After that the microphone heard the two within about 1 ms. A 75-second music
file on both, with the wired speakers offset by 234 ms, had no underruns or resyncs, and the
listener's report was that it was "so in sync it is hard to tell" which speaker was playing.

## Two Bluetooth speakers

Six minutes with the test signal and no correction:

| | Speaker 1 | Speaker 2 |
|---|---|---|
| Underruns / resyncs | 0 / 0 | 0 / 0 |
| Arrival latency | about 423 ms | about 427.5 ms |
| Wobble | about 1 ms | about 1 ms |

The gap stayed between 4.2 and 4.7 ms for five minutes. In the sixth minute both moved about 3 ms
later together and the gap narrowed to about 3.5 ms. There was no drift.

In a later session, after both speakers had powered off and reconnected, the uncorrected gap was
under 1 ms. The offset between two identical Bluetooth speakers is therefore not a constant: it has
to be measured per connection.

A two-minute music file on both was reported as sounding "great".

## Three outputs

Two Bluetooth speakers and the wired speakers. After `--auto-offset` (wired +240.1 ms, one
Bluetooth speaker +1.6 ms) the last readings were 424.4 to 425.8 ms across all three. The
two-minute music run had no underruns or resyncs.

Both Bluetooth speakers were asleep when the calibration run began. It started on the wired
speakers alone and picked each speaker up as it reconnected, 25 and 34 seconds in. One of them
gave few usable microphone readings (quality 0.15 to 0.3), so its alignment is the least certain.

## Live audio

Capturing a browser playing an audiobook into the "Voicemeeter Input" virtual device.

**First run, two Bluetooth speakers.** Clean for 27 seconds. Then both outputs fell about 25 ms
behind within two seconds, at the same moment. The rate correction hit its 3000 ppm limit, a resync
fired, about 20 ms of error remained, and it took 10 seconds to glide back and another 40 to stop
overshooting. The listener heard the speakers go out of sync, then a small drop, then sync again.
On the PC side the two outputs were never more than 4.5 ms apart, so most of what was heard arose
inside the speakers.

The cause was not identified. It was common to both outputs, and coincided with a diagnostic script
that compiles code, so CPU starvation of the audio threads is plausible; a Bluetooth stall is the
other candidate.

Three changes followed: audio threads registered with the multimedia scheduler, the device buffer
raised from 30 to 60 ms (target from 100 to 120 ms), and recovery changed to jump on the unfiltered
measurement with the integral capped.

**Second run, one Bluetooth speaker plus wired, after the changes.** Five minutes logged: no
underruns, no resyncs, error within 1.04 ms, correction within 224 ppm. Reported as "awesome". The
wired offset (237 ms) was taken from earlier sessions, not measured for this one.

The Bluetooth speaker then ran out of battery. It logged four resyncs between 334 and 339 seconds
and disconnected at about 346 seconds, so those belong to the failing link. The wired speakers
carried on alone to the end of the 15-minute run with no underruns or resyncs.

## Tray application

Checked on 2026-12-30 without playing audio, because the PC was in use for a film:

- Device detection: with one Bluetooth headset connected, the wired speakers and the headset's
  stereo endpoint were offered, the headset was marked as Bluetooth, and its hands-free endpoint and
  the virtual devices were left out.
- Decisions, in a dry run: headset ticked gave "direct"; headset and speakers ticked gave
  "together"; a tick for a speaker that was switched off gave no action.
- The device window draws correctly at 100% scaling.

Not checked: changing the Windows output for real, starting the engine from the tray application,
the window appearing when a device connects, standing aside when the output is changed elsewhere,
restoring the output afterwards, and start with Windows.

## Things that went wrong

- **A bad start with two Bluetooth speakers.** In the first two-speaker run, both consumed audio
  slower than real time for about 20 seconds (correction pinned, five resyncs each). Arrival latency
  began near 720 ms and was still falling two minutes later, at about 466 ms. It has not happened
  again in four further starts. Cause unknown; the speakers had just been released by another
  program.
- **Speakers powering off.** These speakers switch themselves off after roughly ten minutes even
  while playing. Runs longer than that have not been possible.
- **Microphone processing.** Before raw mode was used, readings scattered by tens of milliseconds.
- **Speaker auto-mute.** Before the keep-awake tone, the Bluetooth speaker's chirps were not heard
  at all.

## Not yet tested

- Anything longer than about six minutes.
- Live audio on two Bluetooth speakers since the changes above.
- Headphones, and any Bluetooth device other than the two speakers above.
- Any other PC, Bluetooth adapter or virtual device.
- Capturing with the Voicemeeter application closed.
- More than three outputs.
