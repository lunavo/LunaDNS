# 3. Các công tắc

<sub>[English](en/03-switches.md)</sub>

Có hai công tắc: Định tuyến DNS và Proxy SNI. Mỗi công tắc bật/tắt độc lập. Công tắc hiện *"Đang tắt"* hoặc *"Đang bật"* (Định tuyến DNS hiện thêm máy DoH đang trả lời: *"Đang bật · DoH: Cloudflare"*; Proxy SNI hiện thêm cổng và số kết nối: *"Đang bật · cổng 18080 · 33 kết nối"*).

Mọi thay đổi hệ thống được **ghi vào journal trước khi làm**, và hoàn tác theo thứ tự ngược (LIFO). App chỉ động tới thứ do chính nó tạo.

## Bốn khu của cửa sổ

Cửa sổ chính chia theo việc bạn muốn làm, từ trên xuống:

| Khu | Có gì | Xem |
|---|---|---|
| **Kiểm tra** | Kết quả kiểm theo nhóm, **Kiểm tra**, **Áp dụng đề xuất**, **Tìm cấu hình hợp mạng**, **Chẩn đoán**; ngay dưới là mục **Nâng cao** (chỉ Windows) | [Kiểm tra và đề xuất](04-kiem-tra-va-de-xuat.md), [Nâng cao](05-nang-cao.md) |
| **Trạng thái** | Hai công tắc, ô **Tự bật lại** và mục **TÊN MIỀN** | trang này |
| **Cập nhật** | Dòng *"Đang dùng LunaDNS x.y.z"*, **Kiểm tra cập nhật**, **Tự cập nhật danh sách tên miền** | [Cài đặt](01-cai-dat.md#nâng-cấp), [Tự cập nhật danh sách](#tự-cập-nhật-danh-sách) |
| **Gỡ & dọn** | **Tắt hết & khôi phục**, **Gỡ khỏi máy** (bản Setup, và macOS), ô **Tự chạy khi đăng nhập**, **Xoá mọi cấu hình theo mạng**, danh sách **Mạng đã lưu**; bản portable thì có thêm dòng chỉ cách gỡ | [Tắt](#tắt), [Mạng đã lưu](#mạng-đã-lưu), [Tự chạy khi đăng nhập](#tự-chạy-khi-đăng-nhập), [Gỡ và dọn](07-go-va-don-dep.md) |

Các dải báo (thông báo, có bản mới, dịch vụ nền macOS) hiện ở đầu cửa sổ, **mỗi lúc một dải** theo mức ưu tiên (lỗi > mạng mới bị chặn > bật lại tính năng > có bản mới > thông báo thường). Dải còn lại gom vào nút **+N thông báo** (bấm để xem danh sách); đóng dải đang hiện thì dải kế lên. Riêng dải dịch vụ nền macOS luôn ghim riêng ở trên cùng.

## Định tuyến DNS

- Dựng DoH stub tại `127.0.0.1:53`, hỏi Cloudflare (`1.1.1.1`) rồi Google (`8.8.8.8`) làm dự phòng; đổi thứ tự ở [Nâng cao](05-nang-cao.md). Kết nối DoH đi thẳng tới IP, không hỏi DNS hệ thống.
- **Máy DoH bị chặn hoặc chậm:** máy đang hỏi quá 0,5 giây chưa trả lời thì app hỏi thêm máy kế cùng lúc, lấy câu trả lời đến trước. Máy lỗi, hoặc thua máy hỏi sau nó, được cho nghỉ 5 phút: trong lúc đó các tên miền mới đi thẳng máy khoẻ. Hết 5 phút app thử lại máy chính. Nhờ vậy nhà mạng chặn ngầm `1.1.1.1` thì tên miền mới chỉ chậm khoảng 0,5 giây ở vài lần đầu, không phải 3 giây mỗi tên.
- Thẻ hiện máy DoH vừa trả lời: *"Đang bật · DoH: Google (dự phòng)"* nghĩa là máy chính (thường là Cloudflare) đang không trả lời. Chưa có truy vấn nào thì chỉ hiện *"Đang bật"*.
- Thêm **một luật NRPT** tên hiển thị "LunaDNS", Comment bắt đầu bằng `LunaDNS `, gồm các tên miền nhóm **Steam** (`steampowered.com`, `steamcommunity.com`, `steamstatic.com`, `steam-chat.com`, `steamusercontent.com`, `steamgames.com`, `steamcontent.com`, `steamserver.net`, `counter-strike.net`, `dota2.com`, `valvesoftware.com`; mỗi tên có cả dạng domain con), trỏ về `127.0.0.1`.
- Luật của phần mềm khác (VPN, Tailscale…) không bị sửa hay xoá. Nếu một phần mềm khác đã định tuyến DNS cho chính các tên miền này, app không bật và báo *"Một phần mềm khác (VPN, Tailscale…) đang định tuyến DNS cho chính các tên miền này."*
- Lỗi cổng 53 bận: *"Cổng DNS 53 trên 127.0.0.1 đang bị chương trình khác dùng."*
- **Windows:** nếu luật DNS của phần mềm khác đã chiếm một số tên miền, app vẫn bật cho các tên miền còn lại và thẻ hiện cảnh báo vàng *"Bỏ qua N tên miền vì đã có luật DNS của phần mềm khác: …"* (macOS chưa có cảnh báo này).

## Proxy SNI

- Mở proxy HTTP CONNECT ở `127.0.0.1`, cổng đầu tiên trống trong **18080–18090**. Proxy chỉ nhận CONNECT tới tên miền Steam ở cổng 443 và phục vụ `/proxy.pac`.
- Đặt `AutoConfigURL` (Internet Settings của người dùng đăng nhập) thành `http://127.0.0.1:<cổng>/proxy.pac`. Chỉ tên miền Steam đi qua proxy.
- Cắt gói TLS ClientHello theo điểm cắt chọn ở Nâng cao (mặc định **sau byte đầu tiên**).
- Máy đã có PAC hoặc proxy thủ công: app hỏi *"Thay cấu hình proxy hiện có?"*. Đồng ý thì cấu hình cũ được trả lại khi tắt Proxy SNI hoặc thoát. Huỷ thì công tắc không đổi. `AutoConfigURL` ở dạng lạ thì app không ghi đè.
- Tên miền có nhiều IP: IP đang nối quá 1 giây chưa xong thì app nối thêm IP kế cùng lúc (tối đa 3 IP), nên một IP bị chặn ngầm không làm hỏng kết nối.
- Watchdog: proxy chết sẽ được mở lại đúng cổng cũ; lỗi quá 3 lần trong 1 phút thì tính năng tự tắt và báo.
- Hết cổng: *"Không còn cổng trống cho Proxy SNI."*

## Tên miền

Mục **TÊN MIỀN** liệt kê các nhóm tên miền mà hai công tắc định tuyến. Mỗi nhóm hiện số tên miền; **Xem** mở danh sách kèm cột nguồn (*"Có sẵn"* hoặc *"Bản cập nhật dd/MM"*). Danh sách có ba lớp:

1. **Có sẵn:** đóng kèm app, luôn có.
2. **Bản cập nhật:** tên miền bổ sung do LunaDNS phát hành, có chữ ký số. App chỉ nhận bản có chữ ký đúng; lớp này chỉ **thêm** tên miền vào nhóm có sẵn, không xoá gì. Nhóm có thêm tên miền thì hiện *"N tên miền (M từ bản cập nhật)"*.
3. **Tuỳ chỉnh:** tên miền bạn tự thêm. Bản cập nhật **không bao giờ ghi đè** lớp này. Tên miền đã có trong một nhóm đang bật thì hiện ghi chú xám *"Cũng có trong nhóm …"*.

### Tự cập nhật danh sách

Dòng **Tự cập nhật danh sách tên miền** nằm ở khu **Cập nhật**, có công tắc và nút **Cập nhật ngay**. Khi bật, app kiểm bản mới 30 giây sau khi mở rồi mỗi 24 giờ (lỗi mạng thì thử lại sau 1 giờ). Bản mới được áp vào các công tắc đang bật trước, áp xong mới lưu. Tắt công tắc thì app quay về danh sách có sẵn và gỡ tên miền lớp 2 khỏi luật đang chạy.

| Dòng trạng thái | Nghĩa |
|---|---|
| *Bản dd/MM · kiểm lúc HH:mm* | Đang dùng bản cập nhật phát hành ngày dd/MM. |
| *Chưa tải bản nào* | Chưa có bản cập nhật nào hợp lệ; đang dùng danh sách có sẵn. |
| *Đang dùng danh sách có sẵn* | Công tắc đang tắt. |
| *Đã là bản mới nhất* / *Đã thêm N tên miền* | Kết quả của lần bấm **Cập nhật ngay**. |
| *Không tải được, thử lại sau* | Lỗi mạng; app tự thử lại. |
| *Không kiểm được lúc HH:mm, giữ bản dd/MM* | Lần kiểm lỗi; vẫn giữ bản đã có (hoặc *"dùng danh sách có sẵn"* nếu chưa có). |
| *Chữ ký không hợp lệ, giữ bản cũ* | File tải về hỏng, sai chữ ký hoặc ký bằng khoá lạ; bị bỏ qua. |
| *Cần bản LunaDNS mới hơn để đọc danh sách này* | Bản danh sách dùng định dạng mà bản app này chưa đọc được. |
| *Không lưu được cài đặt, giữ như cũ* | Bật/tắt công tắc nhưng không ghi được settings.json; app trả cấu hình về như trước. |
| *Không áp được bản dd/MM, xem Chẩn đoán* | Áp vào công tắc đang bật bị lỗi; app giữ cấu hình cũ. **Chẩn đoán** có khối "Danh sách tên miền cập nhật". |

## Tự bật lại

App nhớ hai công tắc bạn để bật lần cuối và tự bật lại chúng:

- **Windows:** lúc mở app (sau khi hoàn tác phần còn sót của lần chạy trước). Ô có tên *"Tự bật lại khi mở LunaDNS"*.
- **macOS:** lúc dịch vụ nền khởi động, tức là sau khi khởi động lại máy hoặc **Cài lại dịch vụ nền**, kể cả khi chưa mở app. Ô có tên *"Tự bật lại sau khi khởi động máy hoặc cài lại dịch vụ nền"*. Xem [macOS](09-macos.md#dịch-vụ-nền-khuyên-dùng).

Ô nằm ngay dưới hai công tắc, mặc định **bật**. Những gì được nhớ:

- Gạt công tắc bật/tắt, **Áp dụng đề xuất**, **Tìm cấu hình hợp mạng**: nhớ đúng trạng thái sau lệnh đó.
- **Tắt hết & khôi phục**, **Thoát & khôi phục** (macOS: cả Cmd+Q và Quit trên Dock): lần sau không tự bật gì.
- Đăng xuất, tắt máy, tính năng tự dừng vì lỗi lặp lại: vẫn nhớ, lần sau bật lại.

Tự bật **không bao giờ ghi đè proxy/PAC có sẵn** của máy, kể cả khi lần trước bạn đã đồng ý. Chế độ PUBG không tự bật.

Khi một tính năng lần trước để bật mà đang tắt (ô Tự bật lại đang tắt, tự bật lỗi, máy đang dùng proxy/PAC, tính năng tự dừng…), đầu cửa sổ hiện dải *"Định tuyến DNS đang tắt dù lần trước bạn để bật."* kèm lý do và nút **Bật lại**. Nút này bật như gạt công tắc bằng tay (có hộp thoại hỏi thay proxy nếu cần). Bấm **×** để ẩn dải tới khi danh sách tính năng còn thiếu đổi.

## Nhớ cấu hình theo mạng

Khi một cấu hình cho Steam đi qua được (sau **Tìm cấu hình hợp mạng**, hoặc một lần **Kiểm tra** đạt), LunaDNS nhớ nó cho mạng bạn đang dùng, nhận theo router. Lần sau quay lại mạng đó, app tự chuyển sang cấu hình đã lưu. Ở mạng chưa gặp, app Kiểm tra ngầm và, nếu Steam có vẻ bị chặn, hiện dải *"Mạng mới có vẻ chặn Steam."* kèm nút **Tìm cấu hình hợp mạng**. Việc này chỉ chạy khi ít nhất một trong hai công tắc đang bật.

Khu Trạng thái hiện mạng đang dùng và mạng đó đã có cấu hình lưu hay chưa. Không gửi gì ra ngoài; hồ sơ nằm trong `profiles.json` cạnh `settings.json`. **Quên mạng này** ở khu Trạng thái và **Xoá mọi cấu hình theo mạng** ở khu Gỡ & dọn dùng để xoá chúng; Thoát & khôi phục giữ nguyên vì đây không phải thay đổi hệ thống. Bỏ ô **Nhớ cấu hình theo mạng** (dưới ô Tự bật lại) để tắt tính năng.

### Mạng chưa thông (captive portal)

Wi-Fi quán cà phê, khách sạn hay sân bay thường bắt đăng nhập qua một trang web trước khi ra Internet. Lúc đó Steam không vào được là do mạng chưa thông, không phải bị chặn. App thử vài địa chỉ kiểm tra kết nối công khai (của Microsoft, Google, Apple): bị chuyển hướng sang trang đăng nhập hoặc không nối được thì app **không** đánh dấu cấu hình đã lưu là hỏng, **không** hiện dải *"Mạng mới có vẻ chặn Steam."*, mà ghi *"Mạng chưa thông (cần đăng nhập Wi-Fi?)"* và tự kiểm lại sau 30 giây, rồi thưa dần tới tối đa 10 phút một lần (dừng khi bạn đổi mạng). Chỉ cần một địa chỉ trả lời đúng là coi như mạng đã thông, nên chặn quảng cáo bằng Pi-hole không làm hỏng việc này. Đăng nhập Wi-Fi xong, bấm **Kiểm tra** nếu không muốn chờ.

### Mạng đã lưu

Khu **Gỡ & dọn** có danh sách **Mạng đã lưu**: mỗi dòng là tên mạng, lần dùng cuối, máy chủ DoH và kiểu cắt gói của cấu hình đã nhớ, kèm nút **Quên** để xoá riêng mạng đó. **Xoá mọi cấu hình theo mạng** xoá cả danh sách. Khi **Nhớ cấu hình theo mạng** bật và mạng hiện tại đã có hồ sơ, chỉnh tay ở [Nâng cao](05-nang-cao.md) cập nhật luôn hồ sơ đó, nên đổi mạng qua lại không áp lại cấu hình cũ.

### Tự chạy khi đăng nhập

Ô **Tự chạy khi đăng nhập** ở khu **Gỡ & dọn**, mặc định tắt. Bật thì LunaDNS mở xuống khay mỗi lần bạn đăng nhập (xem [Khay hệ thống](02-chay-va-quyen-admin.md#khay-hệ-thống)). Trạng thái ô lấy từ hệ thống, không lưu riêng: Windows là tác vụ `\LunaDNS\Autostart-<SID>` riêng cho từng người dùng; macOS là file `~/Library/LaunchAgents/vn.lunavo.lunadns.app.plist`, tạo bằng quyền người dùng, không cần mật khẩu admin. Tắt ô thì xoá tác vụ/file đó; `--uninstall` (trình gỡ Windows) và nút **Gỡ khỏi máy** trên macOS cũng xoá. Nếu app đã bị chuyển chỗ, ô báo đường dẫn cũ và có nút **Sửa đường dẫn**. Trên macOS phải đặt LunaDNS.app trong thư mục Applications thì mới bật được.
## Chế độ PUBG: chưa hỗ trợ

LunaDNS hiện **không hỗ trợ PUBG**; giao diện không có công tắc hay ô kiểm tra nào cho PUBG. Nếu file hosts còn dòng `# LunaDNS` từ bản thử nghiệm cũ, "Tắt hết & khôi phục" hoặc `--cleanup` sẽ hoàn tác.

## Tắt

- Gạt công tắc tắt: hoàn tác phần của tính năng đó. Nếu hoàn tác lỗi, dịch vụ **vẫn chạy**, mục giữ lại trong journal, thông báo *"Một số thay đổi chưa hoàn tác được…"*, bấm tắt lại để thử tiếp.
- **Tắt hết & khôi phục** (khu **Gỡ & dọn**, hoặc menu khay): tắt mọi công tắc và trả cấu hình mạng như trước (*"Đã tắt hết và trả lại cấu hình mạng như trước."*). Lần sau app không [tự bật lại](#tự-bật-lại) gì.
- Tính năng gặp lỗi lặp lại sẽ tự dừng và báo *"… gặp lỗi lặp lại nên đã được tắt."*
