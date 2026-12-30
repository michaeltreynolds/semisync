using SemiSync.Core;

namespace SemiSync.Audio;

/// <summary>Something that feeds the shared ring and timestamps what it writes.</summary>
public interface IAudioSource : IDisposable
{
    string Name { get; }
    /// <summary>Device being captured, so it is never also used as an output; null for synthetic sources.</summary>
    string? DeviceId { get; }
    int SampleRate { get; }
    int Channels { get; }
    string? Error { get; }
    void Start(SharedRing ring, SourceClock clock);
}
