using System.Globalization;

namespace LunaDns.DomainListSigner;

/// <summary>
/// Serial của domains.json: giờ UTC dạng <c>yyyyMMddHHmmss</c> (14 chữ số). Serial cũ dùng <c>yyyyMMddHHmm</c> (12 chữ số) nên
/// luôn nhỏ hơn serial mới; hai lần ký cách nhau một giây ra hai serial khác nhau và tăng dần (client chỉ nhận serial lớn hơn).
/// </summary>
public static class SerialNumber
{
    public static long From(DateTimeOffset utcNow) =>
        long.Parse(utcNow.UtcDateTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
}
