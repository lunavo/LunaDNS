# LunaDNS 0.13.0: "Kết luận rõ ràng" — thiết kế

Nguồn: thảo luận chức năng/giao diện với Gemini (Antigravity CLI, hai vòng, 05/12/2026), mọi nhận định đã kiểm lại trong code; PO duyệt phương án A ngày 05/12. Bắt đầu **sau khi đợt 0.12.0** (`2026-11-29-lunadns-audit-wave-design.md`, gồm D1 áp nóng, D7 captive portal, D8 WrapPanel) đã gộp `main`.

Vấn đề gốc: người dùng phổ thông không biết "đã vào được Steam chưa". Viên trạng thái ở header chỉ đếm công tắc (`OverallState`, "Đang bật 1/2"); Kiểm tra (`Prober`) chỉ đo đường gốc nên sau khi bật vẫn ghi "Bị lọc SNI · đang né bằng…"; tới 5 banner xếp chồng; "Không thấy bị chặn. Không cần bật gì." là ngõ cụt khi Steam vẫn kẹt.

Đã loại sau khi kiểm (đừng làm lại): "không kéo được cửa sổ" (vùng caption 38 px là cố ý), ép tắt `ProxyEnable` (WinINet ưu tiên PAC), chặn AAAA khi bật Proxy SNI (proxy tự hỏi A).

Quy ước chung như đợt 0.12.0: test đỏ trước xanh sau; chuỗi trong `Strings.resx`; log qua `LoggerMessage`; không đổi định dạng file trên đĩa theo cách bản cũ không đọc được.

## Đo trước khi code (PO, không chặn K1–K3)

| # | Việc | Kết quả dùng cho |
|---|---|---|
| M1 | Trên mạng có IPv6 (Viettel/VNPT/FPT): chỉ bật Định tuyến DNS, mở Steam Store/Community; so với khi tắt IPv6 adapter. | Nếu IPv6 bị lọc SNI mà Prober (chỉ IPv4) báo Ok ⇒ thêm kiểm IPv6 vào K1 hoặc gợi ý bật Proxy SNI. |
| M2 | macOS: bật Proxy SNI, xem `lsof -i :18080` khi mở Store/Community trong Steam client. | Chốt câu chữ K2 trên macOS (có được ghi "qua LunaDNS" cho Store không). |

## K1. Kiểm tra đi qua LunaDNS thật (Core/Probing)

- `RouteCheck` mới, chạy cho các host Steam của `ProbeTargets` (và nhóm khác đang bật, kết quả riêng từng nhóm):
  1. **DNS qua hệ thống** (resolver OS ⇒ đi qua NRPT / `/etc/resolver` / file hosts): khi Định tuyến DNS bật, IP trả về phải khớp tập IP từ DoH (cho phép lệch CDN: chỉ cần không phải `KnownBlockIps` và có giao với DoH hoặc nối TLS được). Lệch ⇒ `DnsNotRouted` (VPN/Tailscale đè luật, hoặc file hosts — xem K5).
  2. **TLS qua proxy đang chạy** khi Proxy SNI bật: `CONNECT host:443` tới `127.0.0.1:<FeatureStatus.ProxyPort>`, bắt tay TLS với SNI thật, kiểm chứng chỉ bình thường. Lỗi ⇒ `ProxyFailed(lý do)`; `503` ⇒ `ProxyBusy`.
  3. Trước hết chạy `ConnectivityCheck` (D7): `Portal`/`Offline` ⇒ kết luận "mạng chưa thông", bỏ qua 1–2.
- Kết quả: `RouteVerdict { Through, DnsNotRouted, ProxyFailed, ProxyBusy, NotOnline, NotApplicable }` theo nhóm.
- Chạy theo sự kiện, **không** gắn timer 2 s: sau khi bật/tắt công tắc thành công, Áp dụng đề xuất, Tìm cấu hình xong, coordinator áp hồ sơ mạng, và sau mỗi lần người dùng bấm Kiểm tra khi có tính năng đang bật. Hạn 8 s tổng, song song theo host.
- Tiêu chí: test với stub DNS giả + proxy giả: proxy nhận CONNECT và bắt tay ⇒ `Through`; resolver hệ thống trả IP chặn ⇒ `DnsNotRouted`; proxy trả 503 ⇒ `ProxyBusy`; ConnectivityCheck Offline ⇒ `NotOnline` và không gọi proxy.

## K2. Thẻ Kết luận thay viên trạng thái (App)

- Ngay dưới header, một thẻ: **một câu kết luận về Steam** + **một nút chính** + nút "…" (menu: Kiểm tra lại, Áp dụng đề xuất, Tìm cấu hình hợp mạng, Chẩn đoán, Mở thư mục log). Kết quả từng nhóm (ProbeLines) thu vào "Chi tiết" mở/đóng dưới thẻ; nhóm ngoài Steam vẫn có trạng thái riêng ở khu Tên miền (không gộp vào câu Steam).
- Bảng trạng thái (mô hình thuần `VerdictCard.From(probe, route, status, busy)` để test, tách khỏi Avalonia):

| Tình huống | Câu (gợi ý, chốt trong plan) | Nút chính |
|---|---|---|
| Chưa kiểm | Chưa kiểm tra mạng này | Kiểm tra |
| Đang kiểm/áp/dò | Đang kiểm tra… / Đang thử 3/12… | Dừng (chỉ khi dò) |
| Mạng chưa thông | Mạng chưa thông. Đăng nhập Wi-Fi rồi kiểm lại | Kiểm tra |
| Không bị chặn, chưa bật gì | Steam không bị chặn trên mạng này | Vẫn không vào được? (K4) |
| Bị chặn, chưa bật đủ | Steam bị chặn (DNS / lọc SNI) | Áp dụng đề xuất |
| Đã bật, K1 `Through` | Đã thử qua LunaDNS: Steam thông | Vẫn không vào được? (phụ) |
| Đã bật, K1 lỗi | Đã bật nhưng Steam còn kẹt: <lý do theo RouteVerdict> | Tìm cấu hình hợp mạng |
| Tính năng lỗi | Cần xử lý: <tính năng> lỗi | Bật lại |

- Không viết "vào được Steam" tuyệt đối: K1 chỉ chứng minh đường qua stub/proxy; macOS chờ M2.
- Icon khay vẫn theo `OverallState` (không đổi trong đợt này).
- Tiêu chí: test `VerdictCard.From` phủ đủ 8 dòng bảng; test câu của dòng "Bị lọc SNI" không còn xuất hiện khi K1 `Through`.

Cập nhật 06/12 (sau review): thêm `RouteVerdict.NeedsSniProxy` (chỉ bật DNS mà bắt tay TLS thường tới IP hệ thống hỏng ⇒ thẻ "cần bật thêm Proxy SNI" + nút Bật Proxy SNI), `ProxyUnverified` (proxy bật nhưng không biết cổng, vd daemon macOS cũ), trạng thái Unreachable (Steam hỏng cả khi né chặn ⇒ "Vẫn không vào được?"), "Nhóm Steam đang tắt" (K1 không chạy). DoH lỗi ⇒ K1 không kết luận DnsNotRouted. Chỉ 503 là ProxyBusy; im lặng/hết hạn ở bước proxy ⇒ ProxyFailed. Thẻ nằm đầu khu Kiểm tra, dưới banner.

## K3. Mỗi lúc một banner (App)

- `BannerQueue`: một khe hiển thị theo ưu tiên: lỗi khởi động/thông báo lỗi > mạng mới bị chặn > bật lại tính năng > có bản mới > thông báo thường. Banner thấp hơn gộp thành nút "+N thông báo" mở danh sách. Đóng banner đang hiện ⇒ banner kế lên.
- **Ngoại lệ:** banner dịch vụ nền macOS (`ShowServiceSetup`) luôn ghim riêng phía trên (nó làm xám công tắc); banner kèm nút "Hiện trong Explorer" của Chẩn đoán không bị gộp khi vừa tạo báo cáo (giữ ngữ cảnh).
- Tiêu chí: test thứ tự ưu tiên, đóng ⇒ banner kế, ghim dịch vụ nền.

## K4. "Vẫn không vào được?" (App)

- Bảng kiểm ngắn mở từ thẻ Kết luận, mỗi dòng một hành động: (1) Thoát hẳn Steam (chuột phải icon Steam ở khay → Exit) rồi mở lại; (2) "Bật cả hai" — bật Định tuyến DNS + Proxy SNI dù Kiểm tra không thấy chặn (Steam CM/IPv6 có thể bị chặn ở chỗ Kiểm tra không đo); (3) Tìm cấu hình hợp mạng; (4) cảnh báo file hosts nếu K5 thấy; (5) Chẩn đoán → gửi báo cáo.
- Tiêu chí: test VM: dòng (4) chỉ hiện khi K5 có kết quả; "Bật cả hai" đi qua đúng lệnh bật của VM (cùng xác nhận, cùng xử lý lỗi).

## K5. Phát hiện dòng file hosts lạ (Core + Platform) — đề xuất thêm 05/12

- Nhiều hướng dẫn tiếng Việt bảo dán IP Steam vào file hosts; hosts được đọc **trước** NRPT/`/etc/resolver` nên LunaDNS không vượt qua được, IP cũ chết là Steam kẹt.
- Đọc (chỉ đọc) `%SystemRoot%\System32\drivers\etc\hosts` / `/etc/hosts`; dòng ánh xạ tên miền đang định tuyến (khớp `DomainMatcher`) mà **không** phải dòng của LunaDNS (dùng lại `HostsEditor.Marker` / quy tắc nhận dòng của quét dọn F7 trong `Core/Hosts/HostsEditor.cs`; đọc qua `HostsFileStore` / `UnixHostsFileStore` hiện có) ⇒ `HostsOverrides` (tên miền, IP).
- Hiện: dòng cảnh báo vàng trong Chi tiết Kiểm tra + K4 (4) + báo cáo chẩn đoán: "File hosts có N dòng cho Steam do phần mềm khác thêm; LunaDNS không vượt được chúng" + nút "Mở thư mục hosts". **Không tự sửa file** của người dùng.
- Tiêu chí: test parser (comment, tab, IPv6, nhiều tên trên một dòng, dòng của LunaDNS bị bỏ qua, mã hoá UTF-16 ⇒ báo không đọc được thay vì ném).

## Thứ tự và cách làm

1. K1 + K5 (Core, độc lập, song song được) — 2 sub-agent Sonnet theo spec này + lệnh verify.
2. K3 (App, nhỏ) rồi K2 + K4 (App, chạm `MainViewModel`/`MainWindow.axaml`/`Strings.resx`, làm tuần tự) — Opus (phán đoán giao diện).
3. Một lượt review đối kháng App (Opus/Fable), sửa, cập nhật `docs/guide` (vi + en: khu Kiểm tra mới, ảnh), README, release notes `v0.13.0` — không bump/tag khi PO chưa duyệt.
4. Gộp `main` (không PR), push; CI Windows + macOS xanh.

Verify: `dotnet build -c Release -warnaserror`; `dotnet test tests/LunaDns.Core.Tests -c Release --no-build`; `dotnet test tests/LunaDns.Platform.Windows.Tests -c Release --no-build`; `dotnet test tests/LunaDns.App.Tests -c Release --no-build -f net8.0-windows`; thử tay: thẻ Kết luận ở 8 tình huống (captive portal giả bằng hotspot điện thoại chưa có mạng), cửa sổ 460 px + DPI 150 %.

## Lộ trình sau 0.13.0 (đã duyệt hướng 05/12, mỗi đợt cần spec riêng)

- **0.14.0 Gọn giao diện:** màn chính (Kết luận, hai công tắc, Tên miền, nút "Tắt hết & khôi phục" vẫn thấy) + trang Cài đặt (Nâng cao, Tự bật lại, Nhớ theo mạng, Cập nhật, Gỡ & dọn, Chẩn đoán/log); toast hệ thống chỉ khi tính năng tự tắt vì lỗi hoặc mạng mới bị chặn (không toast "đã áp hồ sơ"); nhắc *thoát hẳn* Steam sau lần bật đầu, nút "Mở Steam" (`steam://`) chỉ là phụ; cảnh báo proxy quá tải (`503` ⇒ trình duyệt âm thầm đi thẳng do `; DIRECT` trong PAC) trên thẻ Proxy SNI.
- **Sau SignPath (KH7):** giao diện tiếng Anh (resx), sau đó mới theme sáng/High Contrast (Theme.axaml đang thiết kế cứng cho nền tối); nhóm chọn sẵn Discord (ghi rõ không hỗ trợ voice UDP; Epic đã có trong OtherGames); tự cập nhật trong app (tải Setup + kiểm `SHA256SUMS` + Thoát & khôi phục + chạy Setup).
- **Vẫn để "còn cân nhắc":** chia sẻ cho máy khác trong LAN (Steam Deck) — đổi mô hình "chỉ nghe 127.0.0.1"; bản Windows ARM64.
