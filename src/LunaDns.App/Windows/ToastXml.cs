using System.Security;

namespace LunaDns.App;

/// <summary>XML toast dạng ToastGeneric: hai dòng chữ (tiêu đề, nội dung + gợi ý mở từ khay), đã escape.</summary>
internal static class ToastXml
{
    public static string Build(string title, string body) =>
        "<toast><visual><binding template=\"ToastGeneric\"><text>" + SecurityElement.Escape(title) + "</text><text>"
        + SecurityElement.Escape(body + " " + Strings.OpenFromTrayHint) + "</text></binding></visual></toast>";
}
