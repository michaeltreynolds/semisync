# How semisync works

## The problem in one paragraph

A "48,000 samples per second" device really runs at 48,000 times one plus or minus a few hundred
parts per million, and each device differs. Feed two devices from one stream and one of them is
always consuming slightly faster or slower than the audio arrives. The difference has to go
somewhere: into a buffer that slowly fills or empties. Left alone, the buffer's level is the drift
between the speakers, and when it reaches empty or full the result is a gap or a skip.

## The approach

Nothing is slaved to anything. The source is written into one shared buffer, and each output reads
from it independently at a rate it adjusts continuously, so that its own delay stays constant.

```
                         +--------------------+
  source  --packets-->   |     SharedRing     |   stereo float, source sample rate
 (loopback, file,        +--------------------+
  or test signal)           |       |       |        one reader per output,
        |                   v       v       v        each at its own position
        |               OutputChannel  ...  OutputChannel
   SourceClock              |                   |
  "how many frames          v                   v
   exist at time t?"   device buffer       device buffer
                            |                   |
                        speaker A           speaker B
```

Each `OutputChannel` holds its read position a fixed distance behind the source. That distance is
the output's delay. Because every output is held to the same delay (plus a deliberate per-output
offset), the outputs stay aligned with each other without ever being compared directly.

## Components

### `Core/SharedRing`

A power-of-two ring of interleaved stereo floats at the source rate, holding at least four seconds.
There is one writer, the source thread. It publishes a monotonically increasing frame count after
each write, and readers only touch frames below that count, so no locks are needed.

The ring is also every output's delay line. An output with a larger offset simply reads further
back.

### `Core/SourceClock`

Capture delivers audio in bursts (10 ms packets), so "frames written so far" is a staircase.
Measuring an output's delay against a staircase gives a sawtooth, and worse, a sawtooth whose
average wanders as the two devices' packet timings slide past each other.

`SourceClock` turns the staircase into a line. Each packet contributes one sample of
`frames_before_packet - rate * timestamp_of_first_frame`, which is constant for a perfect clock and
drifts slowly for a real one. The smoothed value is the offset of a line with the nominal slope, and
`EstimateWritePosition(t)` evaluates that line at any time.

It also detects a stopped source: a gap of more than 0.3 s between packets increments `Epoch`, and
outputs re-prime themselves when they see the epoch change.

### `Core/OutputChannel`

The heart of the project. `Render` is called by the device thread each time the device wants audio,
and does three things.

**Measure.** The delay is everything captured but not yet played:

```
delay = EstimateWritePosition(now) - readPosition + framesQueuedInDevice * (srcRate / dstRate)
```

The first two terms are what is still in the ring; the third is what is already in the device's
buffer. The result is smoothed over half a second.

**Control.** A PI controller turns the delay error into a relative speed correction:

```
error      = (filteredDelay - target) / srcRate          seconds
correction = Kp * error + Ki * integral(error)           clamped to +/- MaxPpm
step       = (srcRate / dstRate) * (1 + correction)      source frames per output frame
```

Too much delay means the reader is too far behind, so it reads faster. The proportional term
handles disturbances; the integral term learns the device's steady clock mismatch, so the error
settles at zero rather than at whatever offset would be needed to sustain the correction. With the
default gains the loop is critically damped with a natural period of about a minute. The integral
is capped at 500 ppm and frozen while the output is saturated, which stops it winding up.

A correction of 3000 ppm is about five cents of pitch. In normal running it is tens of ppm.

**Resample.** Output frames are produced by reading the ring at a fractional position with a
32-tap Kaiser-windowed sinc (`SincTable`), blending between adjacent rows of a 512-phase table. The
same interpolator does both jobs: converting between sample rates (48 kHz source to a 44.1 kHz
Bluetooth device) and applying the ppm correction. It needs 16 frames of lookahead.

**Start-up and recovery.** A new output primes its read position from the clock estimate, measures
for 30 callbacks without correcting, then jumps so the measured delay equals the target exactly.
After that the controller only handles slow change. If the unfiltered delay is more than `ResyncMs`
off for three callbacks running, something stalled, and the output jumps straight back instead of
gliding. A jump is audible as a click or skip, and each one is counted in `Resyncs`.

If the ring holds too little audio for a callback, the output plays silence without advancing, and
counts an underrun.

### `Audio/`

| File | Role |
|---|---|
| `LoopbackSource` | WASAPI loopback capture of a playback device, event-driven. Uses the packet's device timestamp. Also plays silence into the device, because Windows stops delivering loopback packets when nothing is playing |
| `FileSource`, `TestSource` | Synthetic sources that write 10 ms packets in real time with ideal timestamps |
| `RenderOutput` | One WASAPI shared-mode, event-driven render stream per device. Tops the buffer up on each event and passes the queued frame count to its `OutputChannel` |
| `Engine` | Owns the source and the outputs; starts and stops outputs as devices come and go |
| `MicListener` | Records a microphone with a `SourceClock` of its own and finds a chirp in a time window by matched filter |
| `RawMode` | Requests Windows' raw stream mode for the microphone |
| `Mmcss` | Registers audio threads with the multimedia scheduler |
| `Clock` | The one time base: the performance counter, which WASAPI timestamps also use |

Each device has its own thread. All of them, and the capture thread, share nothing but the ring and
the clock.

## Measuring with a microphone

`TestSource` writes silence with one chirp (an 80 ms sweep from 1.5 to 6.5 kHz) at the start of
every one-second slot. Each output is gated so that it sounds only in slots whose number, modulo
the output count, equals its own index. The outputs therefore take turns, and one microphone can
time each separately.

For each slot, `MicListener.TryLocate` correlates the recording against the chirp over the whole
slot and takes the best match, refined to a fraction of a sample. Subtracting the moment the chirp
entered the source gives that output's end-to-end latency: target delay, device and Bluetooth
latency, travel through the air, and the microphone's own latency. The last two are the same for
every output, give or take the speaker's distance (about 3 ms per metre), so the differences
between outputs are the hardware differences. `--auto-offset` feeds them back as offsets.

Two details matter in practice:

- The microphone must be opened in raw mode. Windows' echo cancellation and noise suppression remove
  the chirps, because they are exactly the PC's own output.
- A quiet 300 Hz tone plays continuously, outside the gate, so that speakers which mute during
  silence are awake when their chirp arrives.

## What the design cannot do

- **See inside a speaker.** The controller equalises delay up to the device buffer. What a Bluetooth
  speaker does after that is only observable acoustically.
- **Calibrate during real audio.** The microphone method needs a known signal that the outputs play
  in turn.
- **Tell applications about its delay.** A video player compensates for the latency its output
  device reports. The virtual device semisync captures from reports almost none, so the player does
  not hold the picture back. Fixing this needs a virtual audio driver that reports the true figure.

## Tests

`tests/SemiSync.Tests/SimulationTests.cs` runs the real `SharedRing`, `SourceClock` and
`OutputChannel` against a simulated source and device whose clocks are wrong by different amounts,
with bursty packets and late callbacks, and asserts no underruns, no resyncs, a steady delay, and a
learned correction equal to the true clock mismatch. `CoreTests.cs` covers the interpolator, the
ring and stall detection.

The tests cannot cover the Windows audio layer or real devices. That is what the microphone
measurement is for.
