using LunaDns.Core.Updates;

namespace LunaDns.App.Updates;

/// <summary>
/// The verified manifest the update button downloads by. Only a check that read the signed index changes it:
/// NewerAvailable holds the new manifest, UpToDate drops it (the index was rolled back, so a withdrawn version is no
/// longer installable), Failed says nothing about the index and keeps it. Reads and writes may come from any thread.
/// </summary>
internal sealed class HeldUpdateManifest
{
    private ReleaseManifest? _manifest;

    public void Record(UpdateCheckResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        switch (result.Status)
        {
            case UpdateStatus.NewerAvailable when result.Manifest is { } manifest:
                Volatile.Write(ref _manifest, manifest);
                break;
            case UpdateStatus.UpToDate:
                Volatile.Write(ref _manifest, null);
                break;
        }
    }

    /// <summary>The held manifest when it is for <paramref name="latest"/>; null otherwise.</summary>
    public ReleaseManifest? For(Version latest) =>
        Volatile.Read(ref _manifest) is { } manifest && manifest.Version == latest ? manifest : null;
}
