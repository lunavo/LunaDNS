# 5. Mục Nâng cao

<sub>[English](en/05-advanced.md)</sub>

Mục **Nâng cao** nằm ở đầu trang **Cài đặt** (bấm bánh răng ở đầu cửa sổ). Mở rộng mục này. Khi tính năng đang chạy, thay đổi **được áp ngay, không cần tắt/bật lại công tắc**: app gộp các chỉnh trong khoảng 0,8 giây rồi áp một lần. Kết nối đang mở giữ nguyên, kết nối mới dùng cài đặt mới; đổi máy chủ DoH thì bộ nhớ đệm DNS được xoá và truy vấn kế tiếp đi tới máy mới. Công tắc đang tắt thì lựa chọn chỉ được lưu. Có trên Windows và macOS (macOS: ô **Tự nhập** của máy chủ DoH chưa có). Lựa chọn lưu ở `%ProgramData%\LunaDNS\settings.json` (macOS: `/Library/Application Support/LunaDNS/settings.json`).

| Tuỳ chọn | Giá trị | Ghi chú |
|---|---|---|
| **Điểm cắt gói** | *Sau byte đầu tiên* (mặc định, `FirstByte`) / *Giữa tên miền (SNI)* (`MidSni`) | **Giữ mặc định.** Trên mạng đã thử, MidSni làm Store Steam màn đen và Kiểm tra ra "Không vào được"; chỉ FirstByte qua được. Chọn MidSni mà lỗi thì chọn lại FirstByte rồi tắt/bật lại Proxy SNI. |
| **Tách TLS record** | bật / tắt (mặc định tắt) | Gửi ClientHello thành hai TLS record, cắt tại điểm chọn ở ô trên (với *Sau byte đầu tiên*, record đầu giữ 6 byte đầu của ClientHello vì có máy chủ TLS (như SChannel của Windows) từ chối record đầu ngắn hơn), để bộ lọc ghép lại gói TCP vẫn không thấy trọn tên miền. Chỉ thử khi Kiểm tra vẫn báo "Không vào được" với cả hai điểm cắt. Bật mà lỗi thì tắt đi rồi tắt/bật lại Proxy SNI. |
| **Độ trễ giữa hai phần (ms, 0–20)** | số nguyên | Chờ giữa hai nửa gói đã cắt. Mặc định 0. Giá trị ngoài khoảng bị kẹp về 0–20. |
| **Máy chủ DoH** | *Cloudflare* (mặc định) / *Google* / *Quad9* / *AdGuard* / *Tự nhập* | Máy được chọn hỏi trước, hai máy dựng sẵn khác làm dự phòng. Bấm **Đo** để đo độ trễ trên mạng của bạn và tự chọn máy nhanh nhất. *Tự nhập*: dán URL `https://…`, bấm **Lưu**; app tìm IP của máy đó qua DoH dựng sẵn (không qua DNS của nhà mạng). Nếu không tìm được, điền IP vào ô "IP (tuỳ chọn)". |

**Kiểm tra cập nhật** và **Gỡ khỏi máy** không thuộc mục này: chúng ở mục **Cập nhật** và **Gỡ & dọn** cũng trong trang **Cài đặt** (xem [Màn chính và trang Cài đặt](03-ba-cong-tac.md#màn-chính-và-trang-cài-đặt), [Nâng cấp](01-cai-dat.md#nâng-cấp), [Gỡ và dọn](07-go-va-don-dep.md)).

Muốn đặt lại mặc định: thoát app (tắt hết) rồi xoá `settings.json`. File hỏng được tự đổi tên `settings.json.corrupt-<thời gian>` và app dùng mặc định.
