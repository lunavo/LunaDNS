namespace LunaDns.Core.Probing;

/// <summary>Kết luận của <see cref="ConnectivityCheck"/> (D7).</summary>
public enum ConnectivityState
{
    /// <summary>Ít nhất một điểm đối chứng trả đúng nội dung mong đợi: mạng ra Internet bình thường.</summary>
    Online,

    /// <summary>Có điểm trả lời nhưng không điểm nào đúng (chuyển hướng, nội dung lạ): nhiều khả năng cần đăng nhập Wi-Fi.</summary>
    Portal,

    /// <summary>Không điểm nào nối được.</summary>
    Offline,
}
