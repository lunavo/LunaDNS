using System.Runtime.InteropServices;
using LunaDns.App.Notifications;
using Microsoft.Extensions.Logging;

namespace LunaDns.App;

/// <summary>
/// Toast WinRT cho app không đóng gói, gọi thẳng qua COM interop tối thiểu (không đổi TFM, không thêm NuGet).
/// Không đăng ký COM activator: bấm toast chỉ đóng nó.
/// </summary>
internal sealed partial class WindowsToastNotifier(ILogger<WindowsToastNotifier> logger) : INotifier
{
    private readonly ILogger _logger = logger;
    private bool _registered;

    public void Show(string title, string body)
    {
        try
        {
            if (!_registered)
            {
                AumidRegistration.Register(AumidRegistration.DefaultRoot, AumidRegistration.Id, "LunaDNS",
                    AumidRegistration.FindIcon(AppContext.BaseDirectory));
                _registered = true;
            }

            ShowToast(AumidRegistration.Id, ToastXml.Build(title, body));
        }
        catch (Exception ex)
        {
            LogShowFailed(ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Không hiện được toast Windows.")]
    private partial void LogShowFailed(Exception ex);

    private static void ShowToast(string aumid, string xml)
    {
        var releases = new List<IntPtr>();
        var hstrings = new List<IntPtr>();
        try
        {
            IntPtr H(string s)
            {
                Check(WindowsCreateString(s, s.Length, out var h));
                hstrings.Add(h);
                return h;
            }

            // Tạo XmlDocument (giao diện mặc định là IXmlDocument) rồi nạp XML qua IXmlDocumentIO.
            Check(RoActivateInstance(H("Windows.Data.Xml.Dom.XmlDocument"), out var doc));
            releases.Add(doc);
            var ioGuid = IidXmlDocumentIO;
            Check(Marshal.QueryInterface(doc, ref ioGuid, out var io));
            releases.Add(io);
            ((IXmlDocumentIO)Marshal.GetObjectForIUnknown(io)).LoadXml(H(xml));
            // Tham số kiểu runtimeclass XmlDocument ở ABI là IXmlDocument*, không phải IInspectable* do RoActivateInstance trả.
            var docGuid = IidXmlDocument;
            Check(Marshal.QueryInterface(doc, ref docGuid, out var xmlDoc));
            releases.Add(xmlDoc);

            var factoryGuid = IidToastNotificationFactory;
            Check(RoGetActivationFactory(H("Windows.UI.Notifications.ToastNotification"), ref factoryGuid, out var factory));
            releases.Add(factory);
            Check(((IToastNotificationFactory)Marshal.GetObjectForIUnknown(factory)).CreateToastNotification(xmlDoc, out var toast));
            releases.Add(toast);

            var staticsGuid = IidToastNotificationManagerStatics;
            Check(RoGetActivationFactory(H("Windows.UI.Notifications.ToastNotificationManager"), ref staticsGuid, out var statics));
            releases.Add(statics);
            Check(((IToastNotificationManagerStatics)Marshal.GetObjectForIUnknown(statics)).CreateToastNotifierWithId(H(aumid), out var notifier));
            releases.Add(notifier);

            Check(((IToastNotifier)Marshal.GetObjectForIUnknown(notifier)).Show(toast));
        }
        finally
        {
            foreach (var h in hstrings) WindowsDeleteString(h);
            foreach (var p in releases) Marshal.Release(p);
        }
    }

    private static void Check(int hr)
    {
        if (hr < 0) Marshal.ThrowExceptionForHR(hr);
    }

    private static readonly Guid IidXmlDocument = new("f7f3a506-1e87-42d6-bcfb-b8c809fa5494");
    private static readonly Guid IidXmlDocumentIO = new("6cd0e74e-ee65-4489-9ebf-ca43e87ba637");
    private static readonly Guid IidToastNotificationFactory = new("04124b20-82c6-4229-b109-fd9ed4662b53");
    private static readonly Guid IidToastNotificationManagerStatics = new("50ac103f-d235-4598-bbef-98fe4d1a3ad4");

    [DllImport("api-ms-win-core-winrt-l1-1-0.dll")]
    private static extern int RoActivateInstance(IntPtr activatableClassId, out IntPtr instance);

    [DllImport("api-ms-win-core-winrt-l1-1-0.dll")]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);

    [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string source, int length, out IntPtr hstring);

    [DllImport("api-ms-win-core-winrt-string-l1-1-0.dll")]
    private static extern void WindowsDeleteString(IntPtr hstring);

    // Mỗi interface WinRT là IInspectable: IUnknown (3 slot) + 3 slot giữ chỗ, rồi mới tới method của interface.
    [ComImport, Guid("6cd0e74e-ee65-4489-9ebf-ca43e87ba637"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IXmlDocumentIO
    {
        void GetIids();
        void GetRuntimeClassName();
        void GetTrustLevel();

        void LoadXml(IntPtr xml);
    }

    [ComImport, Guid("04124b20-82c6-4229-b109-fd9ed4662b53"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotificationFactory
    {
        void GetIids();
        void GetRuntimeClassName();
        void GetTrustLevel();

        [PreserveSig]
        int CreateToastNotification(IntPtr content, out IntPtr notification);
    }

    [ComImport, Guid("50ac103f-d235-4598-bbef-98fe4d1a3ad4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotificationManagerStatics
    {
        void GetIids();
        void GetRuntimeClassName();
        void GetTrustLevel();

        void CreateToastNotifier();

        [PreserveSig]
        int CreateToastNotifierWithId(IntPtr applicationId, out IntPtr notifier);
    }

    [ComImport, Guid("75927b93-03f3-41ec-91d3-6e5bac1b38e7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IToastNotifier
    {
        void GetIids();
        void GetRuntimeClassName();
        void GetTrustLevel();

        [PreserveSig]
        int Show(IntPtr notification);
    }
}
