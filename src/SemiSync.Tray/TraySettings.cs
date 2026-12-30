using System.Text.Json;

namespace SemiSync.Tray;

/// <summary>What the tray app remembers between runs. Stored as JSON in the user's AppData folder.</summary>
public sealed class TraySettings
{
    /// <summary>Devices the user wants sound on. A tick survives the device going away.</summary>
    public HashSet<string> Ticked { get; set; } = new();

    /// <summary>Extra delay per device, in milliseconds, for devices where the user set one.</summary>
    public Dictionary<string, double> Offsets { get; set; } = new();

    /// <summary>
    /// Delay given to a wired device that has no entry in <see cref="Offsets"/>. Bluetooth speakers
    /// play roughly this much later than wired ones, so wired ones are held back to match.
    /// </summary>
    public double WiredOffsetMs { get; set; } = 235;

    /// <summary>Virtual devices to capture from, in order of preference.</summary>
    public List<string> SourcePatterns { get; set; } = new() { "Voicemeeter Input", "CABLE Input" };

    public double TargetMs { get; set; } = 120;
    public int BufferMs { get; set; } = 60;

    /// <summary>
    /// The Windows default from before the app changed it, to put back afterwards. Saved to disk
    /// so it can still be put back if the app is killed while routing.
    /// </summary>
    public string? PreviousDefaultId { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public string Path { get; private set; } = DefaultPath;

    public static string DefaultPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "semisync", "settings.json");

    public double OffsetFor(string deviceId, bool isBluetooth) =>
        Offsets.TryGetValue(deviceId, out double ms) ? ms : isBluetooth ? 0 : WiredOffsetMs;

    public static TraySettings Load(string path)
    {
        TraySettings settings;
        try { settings = JsonSerializer.Deserialize<TraySettings>(File.ReadAllText(path)) ?? new(); }
        catch { settings = new(); }
        settings.Path = path;
        return settings;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.WriteAllText(Path, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch { /* settings are a convenience; never take the audio down over them */ }
    }
}
