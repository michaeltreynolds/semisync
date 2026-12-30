# Roadmap

The aim is a free tool that anyone can install to play audio on several outputs at once, in step
closely enough that it sounds like one system. The prototype's job was to find out whether the
core idea holds. So far it does. The stages below are the intended path, in order; none of them is
built unless it says so.

## 1. Make the prototype trustworthy

The engine has only run for minutes at a time on one machine.

- Long runs: an hour or more, logging error, correction, underruns and resyncs.
- Start-up with several Bluetooth outputs, which went badly once and has not been explained.
- More hardware: headphones, other Bluetooth speakers, other PCs and adapters.
- A second virtual device (VB-CABLE), and capture with no mixer application running.
- Calibration when an output connects, since the offset between Bluetooth devices changes from one
  connection to the next.
- A way to check alignment during real audio, by correlating the microphone against the audio being
  played. Today the microphone can only be used with the test signal.

## 2. A tray application

**Built, not yet used on real audio.** `src/SemiSync.Tray` implements the behaviour below. Still to
do: run it on real devices, an installer, calibration from inside the app, and splitting the engine
into a library (the tray application currently references the command-line project).

The command line is fine for experiments and wrong for daily use. The intended behaviour:

- **Idle by default.** It starts with Windows and does nothing. With no extra outputs in use,
  Windows plays to its normal default device as if semisync were not installed.
- **A device checklist.** When a Bluetooth audio device connects, a small window lists the available
  outputs, including the PC's own speakers, with a checkbox beside each.
- **One device ticked:** point Windows straight at that device, with no routing in between. This
  keeps video lip sync intact for the common single-headphone case.
- **Two or more ticked:** make the virtual device the Windows default and run the engine to the
  ticked devices.
- **Nothing ticked, or everything disconnects:** restore the previous default and step aside.
- **Leave other outputs alone.** It acts only on devices the user has ticked. In particular it must
  not interfere when audio is being sent to a TV by casting.

This needs the engine split out of the console program into a library, a settings store for
offsets and choices, and switching the Windows default device, which Windows offers no supported
programming interface for.

## 3. A virtual audio driver

Two limits of the prototype come from borrowing someone else's virtual device:

- Applications cannot see the delay semisync adds, so video is out of lip sync.
- Users have to install a separate product first.

A purpose-built virtual device would report the real latency to Windows, so players hold the
picture back to match, and would let semisync install as one piece. A Windows audio driver has to
be signed through Microsoft's hardware programme, which is the main cost of this stage.

## 4. Distribution

A signed installer and a winget package, free to use.

## Open questions

- **How good is good enough?** Speakers a few milliseconds apart sound like one. The prototype
  manages about 1 ms right after calibration. How far that degrades over an hour, with no
  recalibration, is not known.
- **Can drift inside a Bluetooth speaker be tracked without a test signal?** If not, long sessions
  may need periodic recalibration, or a quiet probe signal mixed into the audio.
- **How many Bluetooth streams will one adapter carry?** Two works. Three or more is untested.
- **Is the added delay acceptable?** 120 ms plus the slowest device is unnoticeable for listening
  and awkward for anything interactive.
