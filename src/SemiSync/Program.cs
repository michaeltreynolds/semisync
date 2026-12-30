using System.Globalization;
using NAudio.CoreAudioApi;
using SemiSync.Audio;

namespace SemiSync;

internal static class Program
{
    private const string Usage = """
        semisync - play what Windows is playing on several outputs, held in step.

          semisync list
              Show the active playback devices.

          semisync run --out <name>[:offsetMs] [--out ...] [options]
              Capture from the source device and play on every active device whose name contains <name>.
              offsetMs delays that output, e.g. --out "Realtek:180" to hold wired speakers back.

        Options:
          --source <name>     Device to capture from (default "Voicemeeter Input").
          --file <file.wav>   Play a WAV file on a loop instead of capturing a device.
          --target <ms>       Delay every output is held at (default 120).
          --buffer <ms>       Device buffer size (default 60).
          --silent            Run the full pipeline but output silence, for measuring without being heard.
          --test-signal       Play a chirp once a second instead of the captured audio; outputs take turns.
          --measure           With the test signal, time each output's chirp using the microphone.
          --auto-offset       With --measure, delay the earlier outputs until all arrive together.
          --mic <name>        Microphone for --measure (default: the Windows default recording device).
          --measure-log <f>   Write every microphone measurement to a CSV file.
          --seconds <n>       Stop after n seconds.
          --log <file.csv>    Write one row per output per second.
          --kp, --ki, --max-ppm, --resync-ms, --filter <value>
                              Controller tuning; see SyncSettings.

        Keys while running: 1-9 select an output, + / - change its offset by 5 ms, ] / [ by 1 ms, q quits.
        """;

    private static int Main(string[] args)
    {
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        if (args.Length == 0 || args[0] is "-h" or "--help" or "help")
        {
            Console.WriteLine(Usage);
            return 0;
        }

        try
        {
            return args[0] switch
            {
                "list" => List(),
                "run" => Run(args.AsSpan(1)),
                _ => Fail($"Unknown command '{args[0]}'."),
            };
        }
        catch (Exception ex)
        {
            return Fail(ex.Message);
        }
    }

    private static int Fail(string message)
    {
        Console.Error.WriteLine("error: " + message);
        return 1;
    }

    private static int List()
    {
        using var enumerator = new MMDeviceEnumerator();
        string defaultId = "";
        try { defaultId = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia).ID; } catch { }

        foreach (var device in Engine.ActiveRenderDevices(enumerator))
        {
            string format;
            try
            {
                using var client = device.AudioClient;
                format = Formats.Describe(client.MixFormat);
            }
            catch (Exception ex) { format = "unavailable: " + ex.Message; }
            Console.WriteLine($"{(device.ID == defaultId ? "*" : " ")} {device.FriendlyName,-52} {format}");
        }
        Console.WriteLine("(* = current Windows default output)");
        return 0;
    }

    private static int Run(ReadOnlySpan<string> args)
    {
        var options = new EngineOptions();
        double seconds = 0;
        string? logPath = null, micPattern = null, measureLogPath = null;
        bool measure = false, autoOffset = false;

        for (int i = 0; i < args.Length; i++)
        {
            string a = args[i];
            if (a == "--silent") { options.Silent = true; continue; }
            if (a == "--test-signal") { options.TestSignal = true; continue; }
            if (a == "--measure") { options.TestSignal = true; measure = true; continue; }
            if (a == "--auto-offset") { options.TestSignal = true; measure = true; autoOffset = true; continue; }
            if (i + 1 >= args.Length) return Fail($"Missing value for {a}.");
            string v = args[++i];
            switch (a)
            {
                case "--source": options.SourcePattern = v; break;
                case "--file": options.FilePath = v; break;
                case "--out": options.Outputs.Add(ParseOutput(v)); break;
                case "--target": options.Sync.TargetMs = Number(v); break;
                case "--buffer": options.DeviceBufferMs = (int)Number(v); break;
                case "--seconds": seconds = Number(v); break;
                case "--log": logPath = v; break;
                case "--mic": micPattern = v; break;
                case "--measure-log": measureLogPath = v; break;
                case "--kp": options.Sync.Kp = Number(v); break;
                case "--ki": options.Sync.Ki = Number(v); break;
                case "--max-ppm": options.Sync.MaxPpm = Number(v); break;
                case "--resync-ms": options.Sync.ResyncMs = Number(v); break;
                case "--filter": options.Sync.FilterSeconds = Number(v); break;
                default: return Fail($"Unknown option {a}.");
            }
        }
        if (options.Outputs.Count == 0) return Fail("Give at least one --out <name>.");

        using var engine = new Engine(options);
        engine.Log += m => Console.WriteLine($"{DateTime.Now:HH:mm:ss}  {m}");
        engine.Start();

        using var log = logPath is null ? null : new StreamWriter(logPath, append: false);
        log?.WriteLine("seconds,output,delay_ms,error_ms,rate_ppm,padding_ms,underruns,resyncs,locked,source_idle");

        MicListener? mic = null;
        Measurer? measurer = null;
        StreamWriter? measureLog = null;
        if (measure)
        {
            var micDevice = micPattern is null
                ? engine.Enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Multimedia)
                : engine.Enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active)
                    .FirstOrDefault(d => d.FriendlyName.Contains(micPattern, StringComparison.OrdinalIgnoreCase))
                  ?? throw new InvalidOperationException($"No active microphone matches '{micPattern}'.");
            mic = new MicListener(micDevice);
            mic.Start();
            Console.WriteLine($"{DateTime.Now:HH:mm:ss}  microphone: {mic.Name} ({mic.SampleRate} Hz{(mic.Raw ? ", raw" : ", processed")})");
            measurer = new Measurer(engine, mic, engine.TestSource!, autoOffset);
            if (measureLogPath is not null)
            {
                measureLog = new StreamWriter(measureLogPath, append: false);
                measureLog.WriteLine("seconds,output,latency_ms,quality,offset_ms");
                measurer.Log = measureLog;
            }
        }

        bool interactive = !Console.IsInputRedirected;
        int selected = 0;
        bool quit = false;
        Console.CancelKeyPress += (_, e) => { e.Cancel = true; quit = true; };

        double start = Clock.Now();
        double nextStatus = start + 1;
        while (!quit)
        {
            Thread.Sleep(50);
            double now = Clock.Now();
            if (seconds > 0 && now - start >= seconds) break;

            if (interactive)
            {
                while (Console.KeyAvailable)
                {
                    var key = Console.ReadKey(intercept: true);
                    var outs = engine.Outputs;
                    double step = key.KeyChar switch { '+' or '=' => 5, '-' or '_' => -5, ']' => 1, '[' => -1, _ => 0 };
                    if (key.KeyChar is 'q' or 'Q') quit = true;
                    else if (key.KeyChar is >= '1' and <= '9' && key.KeyChar - '1' < outs.Count)
                    {
                        selected = key.KeyChar - '1';
                        Console.WriteLine($"          selected {selected + 1}: {outs[selected].Name}");
                    }
                    else if (step != 0 && selected < outs.Count)
                    {
                        var ch = outs[selected].Channel;
                        ch.OffsetMs = Math.Max(ch.OffsetMs + step, 20 - options.Sync.TargetMs);
                        Console.WriteLine($"          {outs[selected].Name}: offset {ch.OffsetMs:+0;-0;0} ms");
                    }
                }
            }

            measurer?.Poll(now);
            if (now < nextStatus) continue;
            nextStatus += 1;
            engine.Rescan();

            double t = now - start;
            if (engine.Source.Error is { } sourceError) Console.WriteLine($"          source: {sourceError}");
            int n = 0;
            foreach (var o in engine.Outputs)
            {
                n++;
                var c = o.Channel;
                string state = c.SourceIdle ? "idle  " : c.Locked ? "locked" : "warmup";
                Console.WriteLine(
                    $"{t,7:F0}s  {n} {Trim(o.Name, 30),-30} {state}  delay {c.DelayMs,6:F1} ms  err {c.ErrorMs,6:F2} ms  " +
                    $"rate {c.CorrectionPpm,6:F0} ppm  queued {o.PaddingMs,4:F0} ms  underruns {c.Underruns}  resyncs {c.Resyncs}");
                log?.WriteLine(string.Join(',', t.ToString("F1"), Csv(o.Name), c.DelayMs.ToString("F3"), c.ErrorMs.ToString("F3"),
                    c.CorrectionPpm.ToString("F1"), o.PaddingMs.ToString("F1"), c.Underruns, c.Resyncs,
                    c.Locked ? 1 : 0, c.SourceIdle ? 1 : 0));
            }
            if (n == 0) Console.WriteLine($"{t,7:F0}s  waiting for a matching output device...");
            log?.Flush();
        }

        measurer?.PrintSummary();
        foreach (var o in engine.Outputs)
            Console.WriteLine($"final: {o.Name}  offset {o.Channel.OffsetMs:+0.0;-0.0;0.0} ms  underruns {o.Channel.Underruns}  resyncs {o.Channel.Resyncs}");
        measureLog?.Dispose();
        mic?.Dispose();
        return 0;
    }

    private static OutputSpec ParseOutput(string value)
    {
        int colon = value.LastIndexOf(':');
        if (colon > 0 && double.TryParse(value[(colon + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out double offset))
            return new OutputSpec(value[..colon], offset);
        return new OutputSpec(value, 0);
    }

    private static double Number(string v) => double.Parse(v, NumberStyles.Float, CultureInfo.InvariantCulture);
    private static string Trim(string s, int max) => s.Length <= max ? s : s[..max];
    private static string Csv(string s) => "\"" + s.Replace("\"", "\"\"") + "\"";
}
