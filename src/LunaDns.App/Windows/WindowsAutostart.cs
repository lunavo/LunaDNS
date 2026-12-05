using LunaDns.Platform.Windows.Install;

namespace LunaDns.App;

/// <summary>Task \LunaDNS\Autostart-&lt;SID&gt; của người dùng hiện tại (spec F1). Bản portable cũng được: task trỏ exe đang chạy, đổi chỗ thì StalePath.</summary>
internal sealed class WindowsAutostart(IAutostartTaskStore store, string exePath) : IAutostart
{
    public AutostartState Get() => store.ReadExe() switch
    {
        null => AutostartState.Off,
        var registered when string.Equals(registered, exePath, StringComparison.OrdinalIgnoreCase) => AutostartState.On,
        _ => AutostartState.StalePath,
    };

    public void Enable() => store.Register(exePath);

    public void Disable() => store.Delete();
}
