# 4. Kiểm tra và Áp dụng đề xuất

<sub>[English](en/04-check-and-suggestions.md)</sub>

## Kiểm tra

Khu **Kiểm tra** nằm trên cùng cửa sổ (dưới các dải báo). Đầu khu là thẻ **Kết luận**: một câu về Steam và một nút chính. Thẻ này thay cho viên trạng thái ở đầu cửa sổ; biểu tượng khay vẫn theo số công tắc đang bật như trước. Nút **…** (*Thêm thao tác*) ở góc thẻ có: **Kiểm tra lại**, **Áp dụng đề xuất**, **Tìm cấu hình hợp mạng**, **Chẩn đoán** (ghi báo cáo vào thư mục `reports`, xem [Dòng lệnh](06-dong-lenh.md#báo-cáo)) và **Mở thư mục log**. Mục [Nâng cao](05-nang-cao.md) nằm ở trang **Cài đặt** (bánh răng ở đầu cửa sổ).

Nút **Kiểm tra** (cũng tự chạy khi mở app) thử các host mẫu bằng đường mạng **gốc**, không qua LunaDNS:

- Steam: `store.steampowered.com`, `steamcommunity.com`, `api.steampowered.com`, `cdn.akamai.steamstatic.com`, `s.team`

### Thẻ Kết luận

| Thẻ nói | Nghĩa | Nút chính |
|---|---|---|
| Chưa kiểm tra mạng này | Chưa có kết quả cho mạng hiện tại (mới mở app hoặc vừa đổi mạng) | Kiểm tra |
| Đang kiểm tra… / đang thử… | Đang chạy | Dừng (chỉ khi đang dò cấu hình) |
| Mạng chưa thông. Đăng nhập Wi-Fi rồi kiểm lại | Wi-Fi còn đòi đăng nhập hoặc mất kết nối | Kiểm tra |
| Steam không bị chặn trên mạng này | Đường gốc vào được, chưa cần bật gì | Vẫn không vào được? |
| Steam bị chặn (DNS / lọc SNI) | Còn biện pháp cho Steam chưa bật | Áp dụng đề xuất |
| Đã thử qua LunaDNS: Steam thông | Đã bật, và phép thử đi qua LunaDNS đạt | Vẫn không vào được? |
| Đã bật nhưng Steam còn kẹt: *lý do* | Đã bật mà phép thử qua LunaDNS không đạt (xem bên dưới) | Tìm cấu hình hợp mạng (lý do lọc SNI: Bật Proxy SNI) |
| Đã bật; chưa xác minh được đường qua Proxy SNI (dịch vụ nền không báo cổng proxy) | macOS, dịch vụ nền bản cũ: phần DNS đã thử, phần proxy không thử được | Vẫn không vào được? |
| Nhóm Steam đang tắt trong Tên miền: LunaDNS không định tuyến Steam | Đã bật nhưng nhóm Steam không nằm trong danh sách định tuyến | (không có) |
| Cần xử lý: *tính năng* lỗi | Một tính năng bị lỗi | Bật lại (bật bị lỗi) hoặc Thử lại (tắt bị lỗi: tắt lại) |
| Không vào được Steam từ mạng này, kể cả khi né chặn | Không còn gì để bật; có thể mạng lỗi hoặc máy chủ bảo trì | Vẫn không vào được? |

Lý do "còn kẹt": *DNS chưa đi qua LunaDNS (VPN, Tailscale hoặc file hosts đang đè)*, *không nối được Steam qua Proxy SNI*, *Proxy SNI đang quá tải* (xem [Cảnh báo Proxy SNI quá tải](03-ba-cong-tac.md#cảnh-báo-proxy-sni-quá-tải)), hoặc *mạng lọc SNI, cần bật thêm Proxy SNI* (chỉ bật Định tuyến DNS mà bắt tay TLS thường bị cắt; nút chính khi đó là **Bật Proxy SNI**).

**Phép thử "đi qua LunaDNS".** Khi có công tắc đang bật, app thử thêm đường **qua LunaDNS** cho nhóm **Steam** (nhóm khác không có phép thử này): hỏi DNS của hệ thống (khi Định tuyến DNS bật), bắt tay TLS thường tới IP đó (khi Proxy SNI tắt) và bắt tay TLS qua proxy cục bộ (khi Proxy SNI bật). IP khác máy DoH (CDN xoay) hay máy DoH không trả lời thì không bị coi là "DNS chưa đi qua LunaDNS". Tối đa 8 giây. Phép thử chạy sau khi bật/tắt công tắc, Áp dụng đề xuất, Tìm cấu hình, đổi cách cắt gói/máy DoH, **đổi mạng** và mỗi lần bấm **Kiểm tra**; **không** chạy định kỳ, và lần mới huỷ lần cũ đang chạy. Thẻ chỉ nói "đã thử qua LunaDNS", không hứa Steam chắc chắn vào được: hãy mở Steam thật.

**Đổi mạng** thì kết quả cũ bị xoá: thẻ về *"Chưa kiểm tra mạng này"* cho tới lần kiểm kế.

### Chi tiết

Dưới thẻ có mục **Chi tiết** (thu gọn). Mở ra thì thấy kết quả từng nhóm (`Steam: …`) kèm giờ kiểm tra, và cảnh báo file hosts nếu có (xem dưới). Nhóm ngoài Steam vẫn có trạng thái riêng ở mục **Tên miền**, không gộp vào câu về Steam.

Mỗi host nhận một kết luận:

| Kết luận | Nghĩa | Biện pháp đề xuất |
|---|---|---|
| Bình thường | Vào được | không |
| DNS bị chặn | DNS nhà mạng trả sai (đầu độc) | Định tuyến DNS |
| Bị lọc SNI | DNS đúng nhưng bắt tay TLS bị cắt | Định tuyến DNS + Proxy SNI |
| Không vào được | Không vào được kể cả khi né chặn | không (có thể mạng lỗi hoặc máy chủ bảo trì) |

Lỗi thì có thông báo *"Không chạy được kiểm tra…"*, chi tiết trong log. Khi phép thử qua LunaDNS đạt và biện pháp cho kiểu chặn đó đang bật, dòng Steam ghi *"Đường gốc bị chặn, qua LunaDNS thì thông"* thay vì "Bị lọc SNI".

> **Lưu ý:** dòng kết quả đường gốc vẫn đo mạng gốc. Cứ nhìn thẻ Kết luận, rồi thử mở Steam thật.

Mạng chưa thông (Wi-Fi còn đòi đăng nhập, mất kết nối) không bị coi là "chặn Steam": app ghi *"Mạng chưa thông (cần đăng nhập Wi-Fi?)"* và kiểm lại sau; xem [Mạng chưa thông](03-ba-cong-tac.md#mạng-chưa-thông-captive-portal). Khi một host cho kết quả khác Bình thường, app cũng kiểm thông mạng như vậy.

### Vẫn không vào được?

Nút này mở một bảng kiểm ngắn dưới thẻ, làm lần lượt:

1. **Thoát hẳn Steam** (chuột phải icon Steam ở khay → Exit; macOS: Steam → Quit Steam) rồi mở lại: Steam đang chạy giữ kết nối cũ.
2. **Bật cả hai**: bật cả Định tuyến DNS và Proxy SNI, vì Steam có thể bị chặn ở chỗ Kiểm tra không đo (máy chủ CM, IPv6). Có cùng hộp xác nhận như khi bật tay.
3. **Tìm cấu hình hợp mạng.**
4. **File hosts** (chỉ hiện khi tìm thấy dòng lạ, xem dưới) kèm nút **Mở thư mục hosts**.
5. **Chẩn đoán**: tạo báo cáo rồi gửi kèm khi hỏi hỗ trợ.

### Cảnh báo file hosts

Nhiều hướng dẫn cũ bảo dán IP Steam vào file hosts. Hệ điều hành đọc hosts **trước** luật DNS của LunaDNS nên LunaDNS không vượt qua được, và IP cũ chết thì Steam kẹt. Khi Kiểm tra (và khi mở "Vẫn không vào được?"), app **chỉ đọc** file hosts; thấy dòng do phần mềm khác thêm cho tên miền đang định tuyến thì hiện cảnh báo trong **Chi tiết** và ở bước 4: *"File hosts có N dòng đè tên miền đang định tuyến (…): các tên này không đi qua LunaDNS."* LunaDNS **không sửa** file hosts của bạn: nút **Mở thư mục hosts** mở thư mục chứa file để bạn tự xoá dòng không cần. Dòng do LunaDNS tự thêm không bị tính.

## Áp dụng đề xuất

Nút **Áp dụng đề xuất** là nút chính của thẻ Kết luận khi còn biện pháp **cho Steam** chưa bật (lúc nào cũng có trong menu **…**). Bấm thì app bật các công tắc còn thiếu (Định tuyến DNS và/hoặc Proxy SNI). Hết việc thì báo *"Các biện pháp đề xuất cho Steam đều đang bật."*

- Nếu máy đang có proxy riêng, hộp hỏi thay cấu hình proxy vẫn hiện như khi bật tay.
- Không thấy bị chặn: *"Không thấy bị chặn. Không cần bật gì."*

## Tìm cấu hình hợp mạng

Host **ngoài Steam** mà mạng của bạn không vào được ở cả hai lần dò đầu thì bị bỏ qua khi chọn cấu hình; Steam đạt là tính tìm thấy, và app ghi *"Bỏ qua N tên miền không vào được: …"*.

Nút **Tìm cấu hình hợp mạng** tự dò một cấu hình chạy được trên mạng của bạn:

- Đo các máy chủ DoH, rồi kiểm 4 host Steam.
- Nếu còn bị chặn, thử tối đa 8 tổ hợp điểm cắt gói, tách record và độ trễ 0/10 ms, bắt đầu từ tổ hợp đang dùng. Dừng ở tổ hợp đầu tiên cho cả 4 host vào được.
- Tìm được thì app **tự lưu** và bật Định tuyến DNS và/hoặc Proxy SNI nếu cần, không hỏi lại.
- Bấm **Dừng** (hoặc đóng cửa sổ) trong lúc dò thì không đổi gì. Cả lượt dò tối đa 60 giây.
- Trên Windows, kết quả hiện ở mục **Nâng cao** (trang **Cài đặt**) và vẫn sửa tay được.
- Trong lúc dò, các nút Kiểm tra, Áp dụng đề xuất và Đo bị khoá.
