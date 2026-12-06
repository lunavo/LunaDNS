using System.Xml;
using LunaDns.App.Notifications;
using Microsoft.Win32;

namespace LunaDns.App.Tests.Windows;

public sealed class ToastNotifierTests
{
    [Fact]
    public void Toast_xml_escapes_title_and_body_and_ends_with_the_tray_hint()
    {
        var xml = ToastXml.Build("A & <B>", "x \"y\" </text><z/>");

        var doc = new XmlDocument();
        doc.LoadXml(xml);
        var texts = doc.SelectNodes("/toast/visual/binding/text")!;
        Assert.Equal(2, texts.Count);
        Assert.Equal("A & <B>", texts[0]!.InnerText);
        Assert.Equal("x \"y\" </text><z/> " + Strings.OpenFromTrayHint, texts[1]!.InnerText);
        Assert.EndsWith("Mở LunaDNS từ khay.", texts[1]!.InnerText);
    }

    [WindowsFact]
    public void Aumid_registration_writes_display_name_and_optional_icon()
    {
        var root = @"Software\LunaDnsTests\" + Guid.NewGuid().ToString("N");
        try
        {
            AumidRegistration.Register(root, "Test.Id", "LunaDNS", @"C:\x\lunadns.ico");
            using (var key = Registry.CurrentUser.OpenSubKey(root + @"\Test.Id"))
            {
                Assert.Equal("LunaDNS", key!.GetValue("DisplayName"));
                Assert.Equal(@"C:\x\lunadns.ico", key.GetValue("IconUri"));
            }

            AumidRegistration.Register(root, "Test.Id", "LunaDNS", null);
            using var again = Registry.CurrentUser.OpenSubKey(root + @"\Test.Id");
            Assert.Null(again!.GetValue("IconUri"));
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(@"Software\LunaDnsTests", throwOnMissingSubKey: false);
        }
    }

    /// <summary>Chạy thật, hiện một toast trên máy: chỉ khi đặt LUNADNS_TOAST_SMOKE=1 (không thì return sớm).</summary>
    [WindowsFact]
    public void Smoke_real_toast_does_not_throw()
    {
        if (Environment.GetEnvironmentVariable("LUNADNS_TOAST_SMOKE") != "1") return;

        var failures = new List<string>();
        var logger = new CapturingLogger(failures);
        var notifier = new WindowsToastNotifier(logger);
        notifier.Show("LunaDNS (smoke test)", "Thử thông báo, bỏ qua được & <an toàn>.");

        Assert.Empty(failures);
    }

    private sealed class CapturingLogger(List<string> sink) : Microsoft.Extensions.Logging.ILogger<WindowsToastNotifier>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state,
            Exception? exception, Func<TState, Exception?, string> formatter) => sink.Add(formatter(state, exception) + " " + exception);
    }
}
