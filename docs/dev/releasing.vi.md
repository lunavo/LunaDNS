# Phát hành

<sub>[English](releasing.md)</sub>

Bản phát hành do GitHub Actions dựng từ tag phiên bản và nằm ở dạng **nháp (Draft)**. Chưa ai thấy cho tới khi người duy trì bấm phát hành bản nháp.

## Các bước

1. **Tăng phiên bản** trong `src/LunaDns.App/LunaDns.App.csproj` (`<Version>x.y.z</Version>`). Mọi gói đều đọc từ đây.
2. **Viết release notes** ở `docs/release-notes/vx.y.z.md`. File này thành nội dung trang Release. Viết ngắn: thay đổi gì, tải file nào, cảnh báo đã biết (exe chưa ký, SmartScreen, Smart App Control).
3. Commit, rồi gắn tag và đẩy lên:

```bash
git tag vx.y.z
git push origin main vx.y.z
```

4. **Chờ workflow `release`** (`.github/workflows/release.yml`):
   - Job `release-macos` (`macos-latest`): kiểm tag dạng `vX.Y.Z`, build với `-warnaserror`, chạy test Core, Platform.MacOS và App (`net8.0`), chạy `build/publish-macos.sh`.
   - Job `release` (`windows-latest`): kiểm tag khớp `<Version>` và có file release notes, build, chạy test Core, Platform.Windows và App (`net8.0-windows`), chạy `build/publish.ps1`, rồi tạo bản nháp bằng `gh release create --draft`.
   - Phiên bản bắt đầu bằng `0.` tự được đánh dấu **prerelease**.
5. **Thử tay các file trong bản nháp.** Tải về (đăng nhập bằng tài khoản người duy trì mới thấy bản nháp), kiểm `SHA256SUMS.txt`, cài trên máy sạch. Windows Sandbox (`build/sandbox/LunaDNS.wsb`) dùng được cho cả Setup lẫn zip portable.
6. **Ký manifest cập nhật.** Kiểm commit của tag đúng là commit đã gộp; chạy `./build/sign-release.ps1 -Version X.Y.Z` (cần khoá `~/.lunadns/release-2026a.pem`); thiếu `update-manifest.json` thì app chỉ mở trang Release thay vì tự cập nhật.
7. **Phát hành:**

```powershell
./build/publish-release.ps1 -Version X.Y.Z
```

Script làm năm việc và dừng ở lỗi đầu tiên: (1) tải `update-manifest.json` từ bản nháp và kiểm đúng phiên bản này; rồi đọc phiên bản chỉ mục công khai đang ghi, in ra repo, bản phát hành và thay đổi của chỉ mục (ví dụ `0.17.0 -> 0.17.1`), và bắt gõ đúng phiên bản; gõ khác thì dừng, chưa có gì công khai. Chỉ mục đang ghi bản mới hơn thì script từ chối, để gõ nhầm không kéo mọi người dùng về bản cũ; chỉ thêm `-AllowRollback` khi cố ý thu hồi bản lỗi (xem "Thu hồi một bản"); (2) phát hành bản nháp, giữ nguyên nhãn Pre-release; (3) chờ đến khi file Setup tải được thật; (4) đẩy manifest lên release `update-index`; (5) tải chỉ mục về như app và kiểm lại. Chạy lại được sau lỗi ở bước 3 đến 5: cùng phiên bản với chỉ mục không tính là lùi bản. Cần có release `update-index` (xem mục "Chỉ mục cập nhật").

Sau khi phát hành, tuỳ chọn bỏ nhãn prerelease và đánh dấu bản mới nhất:

```bash
gh release edit vx.y.z -R lunavo/LunaDNS --prerelease=false --latest
```

## Các file

| File | Do đâu sinh |
|---|---|
| `LunaDNS-Setup-x.y.z.exe` | `build/publish.ps1` + Inno Setup (`build/installer/LunaDNS.iss`) |
| `LunaDNS-x.y.z-portable.zip` | `build/publish.ps1`; kèm `build/HUONG-DAN.txt` đã điền `{VERSION}` |
| `SHA256SUMS.txt` | `build/publish.ps1` |
| `LunaDNS-x.y.z-macos-arm64.dmg`, `…-macos-x64.dmg` | `build/publish-macos.sh`; kèm `build/HUONG-DAN-macOS.txt` |
| `SHA256SUMS-macos.txt` | `build/publish-macos.sh` |

GitHub tự thêm `Source code (zip)` và `Source code (tar.gz)` vào mọi bản phát hành. Hai file này không có file chạy. Trang [Bắt đầu nhanh](../guide/00-bat-dau-nhanh.md) đã dặn người dùng đừng chọn.

## Dễ vấp

- **Bản nháp vô hình.** Chỉ người duy trì thấy bản nháp. Người dùng mở trang Releases không thấy gì, và app chỉ thấy bản mới khi chỉ mục cập nhật đã trỏ tới nó (`publish-release.ps1` làm việc đó sau khi phát hành). Ai báo "không có bản nào" thì kiểm `gh release list -R lunavo/LunaDNS`.
- **Tag phải khớp `<Version>`**, và phải có `docs/release-notes/vx.y.z.md`, nếu không job Windows dừng trước khi build.
- **Chạy lại cần tag mới**, hoặc xoá tag cũ và bản nháp trước: `gh release create` lỗi nếu release đã có.
- Từ 0.17 app so phiên bản của mình với phiên bản trong chỉ mục đã ký, không so với danh sách release. Bản đến 0.16.1 vẫn đọc API GitHub và bỏ qua tag `update-index`.

## Chỉ mục cập nhật

Release cố định `update-index` (Pre-release, không phải bản cài) có một file, `update-manifest.json`: bản sao nguyên văn manifest đã ký của phiên bản mới nhất. App từ 0.17 chỉ đọc file này, tại `https://github.com/lunavo/LunaDNS/releases/download/update-index/update-manifest.json`. Không gọi API, không có đường dự phòng: không đọc hoặc không kiểm được thì app báo "không kiểm tra được".

Tạo một lần, chỉ khi maintainer quyết định:

```powershell
gh release create update-index -R lunavo/LunaDNS --prerelease --title "Update index" --notes "Signed pointer to the latest LunaDNS version, read by the app. Not an installer; download LunaDNS from the newest vX.Y.Z release."
```

Thứ tự cho 0.17.0: tạo `update-index`, rồi chạy `publish-release.ps1` cho 0.17.0. Lần chạy đó là lần đầu chỉ mục có nội dung. Trước đó bản 0.17.0 dựng thử sẽ báo "không kiểm tra được".

### Thu hồi một bản

Đặt lại `update-manifest.json` của bản tốt trước đó lên chỉ mục. Hoặc chạy script cho bản đó (kiểm manifest, hỏi xác nhận, đọc lại chỉ mục):

```powershell
./build/publish-release.ps1 -Version A.B.C -AllowRollback
```

hoặc làm tay:

```powershell
gh release download vA.B.C -R lunavo/LunaDNS --pattern update-manifest.json
gh release upload update-index update-manifest.json -R lunavo/LunaDNS --clobber
```

Máy đang ở bản tốt đó sẽ thấy "đang dùng bản mới nhất". App đang hiện dải báo bản lỗi sẽ ẩn dải ở lượt kiểm kế tiếp (lúc mở, mỗi 24 giờ, hoặc "Kiểm tra cập nhật") và không tải được bản đó nữa. Máy đã lên bản lỗi không tự lùi.

### Giới hạn đã biết

Ai giữ được bản cũ của chỉ mục (cache, CDN) chỉ làm máy không thấy bản mới; không ép được bản giả hay bản cũ hơn. Trường `issued` chưa dùng.

## Danh sách tên miền (lớp 2)

Nhóm tên miền dựng sẵn nhận thêm tên miền từ file `domains.json` có chữ ký ECDSA P-256, đặt trên release `domain-list`. App tải 30 giây sau khi mở rồi mỗi 24 giờ; phía có quyền (app Admin trên Windows, dịch vụ nền trên macOS) tự xác minh rồi mới áp. Nguồn là `data/domain-list.json`; CI chạy `verify-source` trên file này.

Một lần:

1. `dotnet run --project tools/DomainListSigner -- keygen --out ~/.lunadns/domain-list-2026a.pem`
   (chạy ở gốc repo; thư mục được tạo với quyền chỉ chủ sở hữu. Gõ mật khẩu ít nhất 12 ký tự hai lần, không hiện trên màn hình; sao lưu file PEM ngoại tuyến). Dán khoá công khai in ra vào `DomainListKeys.Production` với keyId `2026a`, commit, merge, phát hành bản app có khoá này. Trước bước này mọi file đều bị từ chối (`UnknownKey`) và app chạy với danh sách có sẵn.
2. `gh release create domain-list --prerelease --title "Domain list" --notes "Signed domain list for LunaDNS (layer 2)."`
   Không đánh dấu *latest*. Tag không có dạng vX.Y.Z nên trình kiểm cập nhật app bỏ qua.

Mỗi lần cập nhật:

1. Sửa `data/domain-list.json`, chạy `dotnet run --project tools/DomainListSigner -- verify-source data/domain-list.json`, merge.
2. `dotnet run --project tools/DomainListSigner -- sign --key ~/.lunadns/domain-list-2026a.pem --key-id 2026a --in data/domain-list.json --out artifacts/domains.json`
3. `gh release upload domain-list artifacts/domains.json --clobber`
4. Tải lại và kiểm: `gh release download domain-list -p domains.json -D /tmp/dl --clobber && dotnet run --project tools/DomainListSigner -- verify /tmp/dl/domains.json`

Giới hạn: file tối đa 64 KB, mỗi nhóm 200 tên miền, toàn file 1000; app chỉ nhận `serial` cao hơn bản đã có. Lớp 2 chỉ thêm vào nhóm có sẵn, không xoá tên miền dựng sẵn, không tạo nhóm, không đụng tên miền người dùng tự thêm.

- **Thu hồi một tên miền thêm nhầm:** xoá khỏi `data/domain-list.json` rồi ký và upload lại (serial mới cao hơn).
- **Lộ khoá:** phát hành bản app bỏ keyId cũ và thêm khoá mới.

## Ký số (chưa làm)

- **Windows:** exe và Setup chưa ký Authenticode, nên SmartScreen cảnh báo và Smart App Control trên Windows 11 chặn hẳn. Workflow có sẵn chỗ cho SignPath: ký `LunaDNS.exe` trước khi Inno Setup đóng gói, rồi ký Setup.
- **macOS:** ký ad-hoc, chưa notarize. Khi có Apple Developer ID: ký bằng `codesign --options runtime` kèm entitlements JIT của .NET, rồi `xcrun notarytool submit --wait` và `xcrun stapler staple` cho từng `.dmg`.
