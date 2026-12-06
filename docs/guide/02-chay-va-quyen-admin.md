# 2. Chạy bằng quyền Admin, khay hệ thống

<sub>[English](en/02-running-as-admin.md)</sub>

## Quyền Admin

`LunaDNS.exe` có manifest `requireAdministrator`: bấm đúp (hoặc mở từ Start menu) là Windows hỏi UAC, **không cần** chuột phải → "Run as administrator". Cần Admin vì app sửa luật NRPT, file hosts và cấu hình proxy của người dùng đăng nhập.

Không có quyền thì tính năng báo: *"Không có quyền sửa cấu hình mạng. Hãy chạy LunaDNS bằng quyền Admin."* Chỉ khi chạy dòng lệnh (xem [Dòng lệnh](06-dong-lenh.md)) mới cần mở PowerShell bằng "Run as administrator".

## Mở app

- Lần mở đầu: app dọn thay đổi còn sót từ lần trước (nếu có), hiện cửa sổ và **tự chạy Kiểm tra**.
- Nếu có thay đổi cũ được hoàn tác, trên cửa sổ có dòng *"Đã hoàn tác N thay đổi còn sót từ lần chạy trước."* Nếu không hoàn tác hết: *"Còn thay đổi từ lần chạy trước chưa hoàn tác được. Bấm "Chẩn đoán" để ghi báo cáo."*
- **Chỉ một bản chạy cùng lúc** (mutex `Global\LunaDNS`). Mở lần hai thì không mở bản mới mà làm cửa sổ cũ hiện lên.

## Khay hệ thống

- Nút **X** chỉ thu cửa sổ xuống khay, app và các công tắc vẫn chạy.
- Bấm trái biểu tượng khay hoặc menu **Mở LunaDNS**: hiện lại cửa sổ.
- Menu khay (macOS: thanh menu) có, từ trên xuống: dòng trạng thái (không bấm được, ví dụ *"DNS: bật · Proxy SNI: tắt"*), **Định tuyến DNS** và **Proxy SNI** (có dấu tích, bấm để bật/tắt như công tắc trong cửa sổ, cùng hộp xác nhận và báo lỗi), **Mở LunaDNS**, **Kiểm tra cập nhật**, **Tắt hết & khôi phục**, **Thoát & khôi phục**. Menu tự cập nhật khi trạng thái đổi.
- Menu **Thoát & khôi phục**: tắt mọi dịch vụ, hoàn tác toàn bộ thay đổi, rồi thoát. Nếu còn mục chưa hoàn tác được, app báo *"Chưa hoàn tác hết thay đổi. Hãy mở lại LunaDNS hoặc chạy LunaDNS.exe --cleanup."*

## Đăng xuất, tắt máy

App cố hoàn tác trong tối đa 4 giây khi phiên kết thúc. Thời gian này chưa được đo chắc chắn trên mọi máy. Nếu không kịp, thay đổi còn trong journal và sẽ được hoàn tác bởi tác vụ dọn dẹp lúc khởi động máy/đăng nhập (bản Setup), ở lần mở app sau, hoặc bằng `--cleanup`. Trong lúc đó Steam có thể không phân giải được tên miền.

## Lưu ý

- Muốn app tự mở khi đăng nhập: bật ô **Tự chạy khi đăng nhập** ở **Cài đặt → Gỡ & dọn** (mặc định tắt). App mở thẳng xuống khay (cờ `--minimized`), khoảng 10 giây sau khi đăng nhập, và vẫn [tự bật lại](03-ba-cong-tac.md#tự-bật-lại) các công tắc như mở bình thường. Windows: tác vụ `\LunaDNS\Autostart` trong Task Scheduler, chạy với quyền cao nên không hiện UAC lúc đăng nhập; bản portable cũng dùng được, tác vụ trỏ tới exe hiện tại. Nếu exe đã dời chỗ, ô báo *"đường dẫn cũ, bật lại để sửa"*. `--uninstall` và nút **Gỡ khỏi máy** xoá tác vụ này.
- Khi tắt app bằng Task Manager (kill), thay đổi **không** được hoàn tác ngay: xem [Gỡ và dọn khi app chết](07-go-va-don-dep.md).
- Mỗi lần chạy (cả dòng lệnh), app khoá quyền `%ProgramData%\LunaDNS`: chỉ SYSTEM và Administrators ghi được. Không khoá được thì app ghi cảnh báo vào log và vẫn chạy.
