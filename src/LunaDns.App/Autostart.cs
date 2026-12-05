namespace LunaDns.App;

internal enum AutostartState
{
    Off,
    On,

    /// <summary>Có task/plist nhưng trỏ tới exe khác (đã chuyển hay đổi tên thư mục): nút "Sửa đường dẫn" ghi lại.</summary>
    StalePath,
}

/// <summary>Tự chạy khi đăng nhập (spec F1). Trạng thái luôn đọc từ hệ thống, không lưu trong settings. Lỗi ném InvalidOperationException/IOException.</summary>
internal interface IAutostart
{
    AutostartState Get();

    /// <summary>Tạo hoặc ghi đè, trỏ tới exe đang chạy.</summary>
    void Enable();

    /// <summary>Xoá nếu có.</summary>
    void Disable();

    /// <summary>Khác null khi không nên bật ở vị trí hiện tại (macOS: app chạy từ chỗ tạm); là gợi ý hiện cho người dùng.</summary>
    string? EnableBlockedReason => null;
}
