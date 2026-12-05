# 4. Kiểm tra và Áp dụng đề xuất

<sub>[English](en/04-check-and-suggestions.md)</sub>

## Kiểm tra

Thẻ kiểm tra nằm ở khu **Kiểm tra**, trên cùng cửa sổ. Cuối thẻ có nút **Chẩn đoán** (ghi báo cáo ra Desktop, xem [Dòng lệnh](06-dong-lenh.md#báo-cáo)); ngay dưới thẻ là mục [Nâng cao](05-nang-cao.md).
Nút **Kiểm tra** (cũng tự chạy khi mở app) thử các host mẫu bằng đường mạng **gốc**, không qua LunaDNS:

- Steam: `store.steampowered.com`, `steamcommunity.com`, `api.steampowered.com`, `cdn.akamai.steamstatic.com`

Mỗi host nhận một kết luận:

| Kết luận | Nghĩa | Biện pháp đề xuất |
|---|---|---|
| Bình thường | Vào được | không |
| DNS bị chặn | DNS nhà mạng trả sai (đầu độc) | Định tuyến DNS |
| Bị lọc SNI | DNS đúng nhưng bắt tay TLS bị cắt | Định tuyến DNS + Proxy SNI |
| Không vào được | Không vào được kể cả khi né chặn | không (có thể mạng lỗi hoặc máy chủ bảo trì) |

Kết quả hiện theo nhóm (`Steam: …`) kèm giờ kiểm tra. Lỗi thì có thông báo *"Không chạy được kiểm tra…"*, chi tiết trong log.

> **Quan trọng:** Kiểm tra đo mạng gốc, nên **sau khi đã bật biện pháp, nó vẫn có thể báo "Bị lọc SNI"**. Đó là bình thường: hãy thử mở Steam thật.

Mạng chưa thông (Wi-Fi còn đòi đăng nhập, mất kết nối) không bị coi là "chặn Steam": app ghi *"Mạng chưa thông (cần đăng nhập Wi-Fi?)"* và kiểm lại sau; xem [Mạng chưa thông](03-ba-cong-tac.md#mạng-chưa-thông-captive-portal). Khi một host cho kết quả khác Bình thường, app cũng kiểm thông mạng như vậy.

## Áp dụng đề xuất

Nút **Áp dụng đề xuất** chỉ hiện khi còn biện pháp **cho Steam** chưa bật. Bấm thì app bật các công tắc còn thiếu (Định tuyến DNS và/hoặc Proxy SNI). Hết việc thì báo *"Các biện pháp đề xuất cho Steam đều đang bật."*

- Nếu máy đang có proxy riêng, hộp hỏi thay cấu hình proxy vẫn hiện như khi bật tay.
- Không thấy bị chặn: *"Không thấy bị chặn. Không cần bật gì."*

## Tìm cấu hình hợp mạng

Host **ngoài Steam** mà mạng của bạn không vào được ở cả hai lần dò đầu thì bị bỏ qua khi chọn cấu hình; Steam đạt là tính tìm thấy, và app ghi *"Bỏ qua N tên miền không vào được: …"*.

Nút **Tìm cấu hình hợp mạng** tự dò một cấu hình chạy được trên mạng của bạn:

- Đo các máy chủ DoH, rồi kiểm 4 host Steam.
- Nếu còn bị chặn, thử tối đa 8 tổ hợp điểm cắt gói, tách record và độ trễ 0/10 ms, bắt đầu từ tổ hợp đang dùng. Dừng ở tổ hợp đầu tiên cho cả 4 host vào được.
- Tìm được thì app **tự lưu** và bật Định tuyến DNS và/hoặc Proxy SNI nếu cần, không hỏi lại.
- Bấm **Dừng** (hoặc đóng cửa sổ) trong lúc dò thì không đổi gì. Cả lượt dò tối đa 60 giây.
- Trên Windows, kết quả hiện ở mục **Nâng cao** và vẫn sửa tay được.
- Trong lúc dò, các nút Kiểm tra, Áp dụng đề xuất và Đo bị khoá.
