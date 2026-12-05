# LunaDNS: đợt rà soát 29/11/2026 (sửa lỗi độ bền + tính năng) — thiết kế

Nguồn: rà soát 4 vùng mã (Core mạng, Core dữ liệu, App + Windows, macOS + build + docs) trên main `ee06c7c` (v0.11.0), 56 phát hiện có dẫn chứng file:dòng. PO chọn các gói A, B, C, D, E, F1, Khay, G (29/11). Dự kiến phát hành trong **0.12.0**.

Không làm trong đợt này (L, cần thiết kế riêng): IPv6 toàn tuyến; kiểm công thức cắt bằng ClientHello kiểu Chromium thay vì SslStream; half-close trong TlsTunnel; đổi khởi động lại dịch vụ thành nạp nóng không rơi định tuyến; giao diện tiếng Anh; test trực tiếp MainViewModel.

Quy ước chung: mỗi mục có test (đỏ trước, xanh sau); chuỗi giao diện tiếng Việt trong `Strings.resx`; log qua `LoggerMessage`; không đổi định dạng file trên đĩa theo cách bản cũ không đọc được.

## A. Mạng/DoH bền hơn (Core/Dns, Core/Proxy, Core/Domains/DomainDenyList)

| # | Việc | Tiêu chí xong |
|---|---|---|
| A1 | `DohClient.ConnectToBootstrapAsync` đua các IP bootstrap bằng `StaggeredRace` (giãn 250 ms) thay vì thử tuần tự trong cùng hạn 3 s. | Test: IP đầu nuốt gói (không trả lời) thì IP thứ hai vẫn nối được trong hạn; IP đầu từ chối ngay thì không chờ. |
| A2 | Vòng nhận UDP/TCP của `DohStubServer`, vòng accept của `SplitProxy`, `SniForwarder`: lỗi socket lạ thì log, nghỉ ngắn (50 ms, tăng tới 1 s) rồi chạy tiếp; chỉ dừng khi huỷ hoặc socket đã dispose. | Test bằng listener giả ném `SocketException` một lần: dịch vụ vẫn trả lời truy vấn sau đó. |
| A3 | `DnsQueryHandler`: mọi ngoại lệ không phải huỷ-do-tắt từ upstream ⇒ trả SERVFAIL ngay. | Test: upstream ném `InvalidOperationException` ⇒ client nhận SERVFAIL. |
| A4 | `DohClient`: câu trả lời RCODE SERVFAIL/REFUSED coi như lỗi máy chủ đó, thử máy kế; nếu mọi máy đều trả vậy thì trả nguyên câu trả lời cuối (không biến thành lỗi mạng). NXDOMAIN/NOERROR vẫn là kết quả cuối. | Test với hai máy giả: máy 1 SERVFAIL, máy 2 NOERROR ⇒ nhận NOERROR, máy 1 vào cooldown. |
| A5 | Không hạ máy chủ chính 5 phút chỉ vì chậm hơn mốc hedge một lần: máy chậm-nhưng-sống chỉ vào cooldown sau 3 lần thua liên tiếp; máy lỗi vẫn vào cooldown ngay. | Test đồng hồ giả: thua 1–2 lần vẫn là máy đầu; lần 3 mới đổi. |
| A6 | Gộp truy vấn đang bay: `DnsQueryHandler` và `DohHostResolver` dùng chung một map `(tên, loại) → Task` cho truy vấn chưa có trong cache. | Test: 20 truy vấn cùng tên đồng thời ⇒ upstream giả nhận đúng 1. |
| A7 | `DomainDenyList` thêm host DoH mà LunaDNS dùng: `dns.quad9.net`, `unfiltered.adguard-dns.com` (và mọi host trong `DohCatalog`). | Test: mọi host của `DohCatalog` đều bị chặn làm tên miền tuỳ chỉnh. |
| A8 | `DohLatencyMeter` trả thông điệp tiếng Việt theo loại lỗi (hết giờ, không nối được, TLS lỗi, trả lời sai) thay cho `ex.Message`. | Test mỗi loại lỗi ra chuỗi cố định. |
| A9 | `SplitProxy` hết 256 chỗ thì trả `503` rồi đóng; lỗi phân giải DoH và lỗi TCP được log khác nhau (vẫn trả 502). | Test: kết nối thứ 257 nhận `HTTP/1.1 503`. |

## B. Tự dò chính xác hơn (Core/Probing, App/TuneText)

| # | Việc | Tiêu chí xong |
|---|---|---|
| B1 | `Prober` và `NetworkTuner` thử tối đa 3 IP DoH như `TcpUpstreamConnector`; host đạt nếu một IP đạt. | Test: IP đầu chết, IP hai sống ⇒ Ok / candidate đạt. |
| B2 | Host **Unreachable ở cả hai lần dò cơ sở** (không nối TCP được tới mọi IP) hoặc không có IP DoH bị loại khỏi tiêu chí, miễn nó không thuộc nhóm Steam. `TuneResult` có thêm `SkippedHosts`. Nếu mọi host Steam đạt ⇒ `Found` kèm danh sách bỏ qua; giao diện ghi "Bỏ qua N tên miền không vào được: …". | Sửa test `Host_without_doh_address_never_passes` theo luật mới; test mới: Steam đạt + Reddit chết ⇒ Found + SkippedHosts=[reddit]. |

## C. Dữ liệu & nhật ký bền (Core/Settings, Core/Journal, Core/Features, Core/Domains, tools/DomainListSigner)

| # | Việc | Tiêu chí xong |
|---|---|---|
| C1 | Một helper `AtomicFile` (ghi tạm + flush tới đĩa + move) dùng cho settings, profiles, domain-list; đọc lỗi IO ⇒ log + dùng mặc định, không ném; đổi tên file hỏng (quarantine) thất bại cũng không ném. | Test: file bị khoá/đọc lỗi ⇒ Load trả mặc định; quarantine lỗi ⇒ vẫn trả mặc định. |
| C2 | `ChangeJournal.Rollback`: revert thành công mà `Save` lỗi thì không tính là revert hỏng; thử lưu lại cuối vòng, báo riêng lỗi lưu. | Test store giả ném ở Save: kết quả rollback không có mục hỏng, có cờ lưu lỗi. |
| C3 | Mục journal có `Op` lạ (bản mới hơn ghi rồi hạ cấp): không ném `KeyNotFoundException`, giữ nguyên mục cho bản sau, không chặn tự bật lại; `JournalCoverage` coi là Unknown. | Test: journal có Op lạ ⇒ rollback bỏ qua, coverage Unknown, auto-resume vẫn chạy. |
| C4 | `FeatureSet.EnableCoreAsync` và vòng watchdog bắt mọi ngoại lệ (trừ huỷ): đánh dấu tính năng lỗi, không để task fire-and-forget chết lặng. | Test: dịch vụ giả ném `InvalidOperationException` lúc khởi động lại ⇒ tính năng báo lỗi, watchdog vẫn sống. |
| C5 | `DomainListSigner`: serial `yyyyMMddHHmmss` (vẫn lớn hơn mọi serial 12 chữ số cũ); thêm project test cho signer. | Test: hai lần ký cách nhau 1 s ra serial tăng; bản client cũ so sánh số vẫn coi là mới hơn. |
| C6 | `DomainPolicy`: thêm tên miền con của tên miền tuỳ chỉnh đã có (hoặc ngược lại) ⇒ báo trùng. | Test hai chiều. |
| C7 | Test còn thiếu: `DomainDenyListTests`, lỗi IO của các store. | Có file test. |

## D. Dễ dùng hơn (App)

| # | Việc | Tiêu chí xong |
|---|---|---|
| D1 | Đổi mục Nâng cao (điểm cắt, cắt record, độ trễ, DoH) khi tính năng đang chạy ⇒ áp ngay, gộp thay đổi trong 800 ms. Bỏ câu "có hiệu lực ở lần bật kế tiếp". **Sửa 05/12 (thảo luận Gemini, PO duyệt): không đi qua `ReapplyTuningAsync` (khởi động lại ⇒ rớt mọi kết nối Steam đang mở mỗi lần chỉnh).** Áp nóng: (a) `SplitProxy` đọc điểm cắt/record/độ trễ từ một ô `volatile` (`UpdateTuning(...)`) lúc mở **mỗi kết nối mới**, kết nối đang chạy giữ nguyên; (b) đổi DoH ⇒ `DnsQueryHandler` và `DohHostResolver` của proxy đổi `IDnsUpstream` qua một holder (`SwapUpstream`), xoá `DnsCache`/`InFlightQueries`, `DohClient` cũ dispose sau khi truy vấn đang bay xong (tối đa 5 s); stub vẫn giữ cổng 53/15353, NRPT/PAC/resolver không đụng tới. `FeatureSet.ApplyTuningLiveAsync` gọi các bước này dưới `_gate`; dịch vụ không hỗ trợ áp nóng (nếu có) mới rơi về `ReapplyTuningAsync`. macOS: daemon `set-tuning` dùng cùng đường. Đây là phần hẹp của mục "nạp nóng" đang để ngoài đợt (dòng 5): chỉ tuning + DoH, không đổi cổng/danh sách tên miền. | Test bộ gộp: 5 thay đổi trong 800 ms ⇒ 1 lần áp; tính năng tắt ⇒ chỉ lưu. Test proxy: một kết nối đang mở sống qua `UpdateTuning`, kết nối mới dùng điểm cắt mới. Test stub: đổi DoH ⇒ cùng cổng, truy vấn kế tiếp tới upstream mới, upstream cũ được dispose, không truy vấn nào nhận lỗi trong lúc đổi. |
| D2 | Khi "Nhớ cấu hình theo mạng" bật và mạng hiện tại đã có hồ sơ, thay đổi tay ở Nâng cao cập nhật luôn hồ sơ đó (hết cảnh hồ sơ ghi đè sau khi mạng chập chờn). | Test coordinator: đổi tay rồi đổi mạng qua lại ⇒ không áp lại cấu hình cũ. |
| D3 | `DnsRouteSnapshot.SkippedNamespaces` không rỗng ⇒ thẻ Định tuyến DNS hiện cảnh báo vàng "Bỏ qua N tên miền vì đã có luật DNS của phần mềm khác: …" + log. | Test bộ định dạng chuỗi; controller trả danh sách bỏ qua lên VM. |
| D4 | Danh sách mạng đã lưu trong mục Bảo trì: nhãn, lần dùng cuối, DoH, kiểu cắt; nút "Quên" từng dòng; giữ "Xoá mọi cấu hình theo mạng". | Test store/VM liệt kê và xoá một mục. |
| D5 | Kiểm cập nhật lại mỗi 24 h khi app chạy (không chỉ lúc mở); banner có "Xem ghi chú" (mở trang release) và "Bỏ qua bản này" (lưu `SkippedUpdateVersion` trong settings; bản mới hơn nữa vẫn báo). Vẫn tính prerelease (mọi bản hiện là prerelease). | Test lịch kiểm với đồng hồ giả; test bỏ qua phiên bản. |
| D6 | Báo cáo chẩn đoán thêm: phiên bản app, DoH, điểm cắt/record/độ trễ, nhóm tên miền, số tên miền tuỳ chỉnh, tính năng đang chạy, Wanted/AutoResume, nhớ theo mạng + mạng hiện tại có hồ sơ không + id yếu/mạnh. Đổi `WindowsVersion` → `OsVersion`. | Test báo cáo chứa các dòng mới, không lộ URL DoH tuỳ chỉnh đầy đủ (chỉ host). |
| D7 | **(Thêm 05/12)** Wi-Fi có captive portal / mạng chưa thông không bị coi là "chặn Steam". `Core/Probing/ConnectivityCheck`: HTTP thường tới ≥2 điểm đối chứng của các hãng khác nhau (`www.msftconnecttest.com/connecttest.txt`, `connectivitycheck.gstatic.com/generate_204`, `captive.apple.com/hotspot-detect.html`), so nội dung/mã mong đợi ⇒ `Online` / `Portal` (bị chuyển hướng hoặc nội dung lạ ở mọi điểm) / `Offline` (không điểm nào nối được). Chỉ cần MỘT điểm đúng là `Online` (người dùng chặn telemetry bằng Pi-hole không làm hỏng). `NetworkProfileCoordinator.RecordAsync`: kết quả không Passes mà kiểm đối chứng ra `Portal`/`Offline` ⇒ không `MarkStale`, không banner, log "chưa thông mạng", và kiểm lại sau 30 s → 60 s → 120 s … tối đa 10 phút (huỷ khi đổi mạng). Sửa luôn `_handled` (`NetworkProfileCoordinator.cs:68`): lượt kết thúc vì chưa thông mạng thì bỏ đánh dấu để lượt kiểm lại được chạy. Kiểm tra do người dùng bấm: dòng kết quả ghi "Mạng chưa thông (cần đăng nhập Wi-Fi?)" thay cho các dòng Không vào được. | Test `ConnectivityCheck` với HTTP giả: 1 điểm đúng ⇒ Online; mọi điểm chuyển hướng ⇒ Portal; mọi điểm lỗi nối ⇒ Offline. Test coordinator: Portal ⇒ hồ sơ không Stale, `ShowBlocked=false`, có lượt kiểm lại; lượt kiểm lại Passes ⇒ lưu hồ sơ. |
| D8 | **(Thêm 05/12)** Hàng nút khu Kiểm tra (`MainWindow.axaml:197`) và dòng mạng + "Quên mạng này" (`:262`) đổi `StackPanel` ngang thành `WrapPanel`: cửa sổ 460 px hoặc DPI 150 % không cắt nút. | Thử tay ở `MinWidth` + scale 150 % (ảnh trước/sau gửi PO); không cần test tự động. |

## Khay. Menu khay / thanh menu đầy đủ hơn (App.axaml.cs)

Thứ tự: dòng trạng thái (không bấm được, ví dụ "DNS: bật · Proxy SNI: tắt"), "Định tuyến DNS" (có dấu tích), "Proxy SNI" (có dấu tích), tách, "Mở LunaDNS", "Kiểm tra cập nhật", tách, "Tắt hết & khôi phục", "Thoát & khôi phục". Bật/tắt từ khay đi qua đúng lệnh của VM (cùng xác nhận, cùng xử lý lỗi). Menu cập nhật khi trạng thái đổi. Tiêu chí: test phần dựng mô hình menu (tách khỏi Avalonia) theo trạng thái.

## F1. Tự chạy khi đăng nhập

- Công tắc "Tự chạy khi đăng nhập" trong mục Bảo trì, mặc định tắt. Trạng thái đọc từ hệ thống (task/plist có tồn tại và trỏ đúng exe không), không lưu riêng trong settings.
- Cờ dòng lệnh mới `--minimized`: mở app thẳng xuống khay, không hiện cửa sổ (vẫn tự bật lại theo F1-auto-resume như mở bình thường).
- **Windows:** task `\LunaDNS\Autostart`, `LogonTrigger` cho đúng người dùng hiện tại (UserId = SID), `RunLevel HighestAvailable`, `LogonType InteractiveToken` (app cần quyền admin, task tránh UAC lúc đăng nhập), `ExecutionTimeLimit PT0S`, `MultipleInstancesPolicy IgnoreNew`, trễ 10 s, action `"<exe>" --minimized`. Bản portable cũng được, task trỏ exe hiện tại; nếu task trỏ exe khác ⇒ công tắc hiện "đường dẫn cũ, bật lại để sửa". `--uninstall` và nút Gỡ xoá task. Dùng lại khuôn `CleanupTaskDefinition`/`SchtasksCleanupTaskStore`.
- **macOS:** LaunchAgent `~/Library/LaunchAgents/vn.lunavo.lunadns.app.plist`, `RunAtLoad`, `ProgramArguments` = [binary trong bundle đang chạy, `--minimized`]; ghi/xoá bằng quyền người dùng, không cần root.
- Tiêu chí: test XML task, test plist, test parse `--minimized`, test VM công tắc với store giả.

## E. macOS ngang Windows (App/MacOS, Platform.MacOS, MacCli, build)

| # | Việc | Tiêu chí xong |
|---|---|---|
| E1 | Hiện mục Nâng cao trên macOS (điểm cắt, record, độ trễ, DoH dựng sẵn) qua `set-tuning` của daemon; DoH tuỳ chỉnh vẫn ẩn trên macOS nếu `DaemonTuning` chưa mang URL (ghi rõ lý do trong code). Sửa chú thích sai ở `PlatformInfo.cs`. | Test controller daemon giả: đổi Nâng cao ⇒ gửi `set-tuning` đúng giá trị. |
| E2 | Nút "Gỡ khỏi máy" trên macOS: chạy `lunadns uninstall` qua cùng đường xin quyền admin với cài đặt (`DaemonSetup`), rồi thoát app. | Test lệnh dựng ra đúng. |
| E3 | Daemon áp lại PAC khi danh sách dịch vụ mạng đổi (quét `networksetup -listallnetworkservices` mỗi 30 s khi proxy đang bật; dịch vụ mới ⇒ đặt PAC + ghi journal). | Test với `networksetup` giả: thêm dịch vụ ⇒ được đặt PAC. |
| E4 | `DaemonServer` phục vụ song song (tối đa 8 kết nối), một client treo không chặn client khác. | Test: client 1 im lặng, client 2 vẫn được trả lời < 1 s. |
| E5 | `Installer` cài kiểu giao dịch: chép vào thư mục tạm cạnh đích, xong mới đổi tên; lỗi giữa chừng giữ bản cũ. | Test với thư mục tạm. |
| E6 | `build/run-macos.sh` truyền `-p:Version` như bản publish; `MacCli` có `--version`, tuỳ chọn lạ ⇒ báo lỗi + mã 2; cờ chỉ dành cho Windows trên app macOS ⇒ in thông báo. | Test parse CLI. |
| E7 | `NetworkSetupAutoProxy`: chỉ coi là AccessDenied khi mã lỗi/thông điệp đúng dạng quyền, không chỉ vì chuỗi chứa "root". | Test với thông điệp chứa tên dịch vụ "Rootless". |
| E8 | Thêm project `LunaDns.MacCli.Tests` (chạy ở CI macOS) cho E5, E6. | CI macOS xanh. |

## G. Tài liệu

README/README.vi: trạng thái 0.12.x, hồ sơ theo mạng, tự chạy khi đăng nhập, Nâng cao trên macOS, nút Gỡ trên macOS; cập nhật mục "What's missing". `docs/guide` (vi + en): phần macOS cho cài/quyền admin/gỡ, mục Bảo trì mới, khay mới. Release notes `docs/release-notes/v0.12.0.md` (Việt rồi English) — **không** bump/tag khi PO chưa duyệt.

## Thứ tự và cách làm

1. Đợt 1 (song song, mỗi gói một worktree): A, B, C — chỉ chạm Core (+ `TuneText`/`Strings.resx` cho B2).
2. Gộp vào `feat/audit-wave`, build + test đủ.
3. Đợt 2 (tuần tự trên `feat/audit-wave`, vì cùng chạm `MainViewModel`/`MainWindow.axaml`/`Strings.resx`): D → Khay → F1 → E.
4. Review đối kháng hai lượt (Core, App/macOS), sửa, G, gộp `main` (không PR), push; CI Windows + macOS xanh.

Verify: `dotnet build -c Release -warnaserror`; `dotnet test tests/LunaDns.Core.Tests -c Release --no-build`; `dotnet test tests/LunaDns.Platform.Windows.Tests -c Release --no-build`; `dotnet test tests/LunaDns.App.Tests -c Release --no-build -f net8.0-windows`; phần macOS chỉ xác nhận được bằng CI macOS + PO thử tay trên Mac.
