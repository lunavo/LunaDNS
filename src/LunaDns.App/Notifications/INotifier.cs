namespace LunaDns.App.Notifications;

/// <summary>Thông báo hệ thống (spec 0.14 L2). Cài đặt theo nền tảng; lỗi khi hiện chỉ được log, không ném.</summary>
internal interface INotifier
{
    void Show(string title, string body);
}
