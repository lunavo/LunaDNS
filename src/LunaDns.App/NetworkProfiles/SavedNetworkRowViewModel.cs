using System.Globalization;
using LunaDns.App.ViewModels;
using LunaDns.Core.Settings;

namespace LunaDns.App.NetworkProfiles;

/// <summary>D4: một dòng trong danh sách mạng đã lưu: nhãn, lần dùng cuối, DoH, kiểu cắt và nút Quên.</summary>
internal sealed class SavedNetworkRowViewModel
{
    public SavedNetworkRowViewModel(NetworkProfile profile, Action<string> forget, Action<Exception> onError)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(forget);
        Id = profile.Id;
        Label = profile.Label;
        var detail = Strings.Format(nameof(Strings.SavedNetworkDetailFormat),
            profile.LastSeen.ToLocalTime().ToString("dd/MM", CultureInfo.InvariantCulture),
            TuneText.DohName(profile.Doh),
            TuneText.Candidate(profile.Candidate));
        Detail = profile.Stale ? $"{detail} · {Strings.SavedNetworkStale}" : detail;
        ForgetCommand = new AsyncCommand(() =>
        {
            forget(Id);
            return Task.CompletedTask;
        }, onError);
    }

    public string Id { get; }

    public string Label { get; }

    public string Detail { get; }

    public AsyncCommand ForgetCommand { get; }

    public string AutomationName => $"{Strings.ForgetSavedNetwork}: {Label}";
}
