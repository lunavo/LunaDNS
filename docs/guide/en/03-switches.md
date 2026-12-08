# 3. The switches

<sub>[Tiếng Việt](../03-ba-cong-tac.md)</sub>

There are two switches: Định tuyến DNS (DNS routing) and Proxy SNI (SNI proxy). Each switch turns on and off independently. A switch shows *"Đang tắt"* (Off) or *"Đang bật"* (On) (DNS routing also shows the DoH server that is answering: *"Đang bật · DoH: Cloudflare"*, "On · DoH: Cloudflare"; Proxy SNI also shows the port and the number of connections: *"Đang bật · cổng 18080 · 33 kết nối"*, "On · port 18080 · 33 connections").

Every system change is **written to the journal before it is made**, and undone in reverse order (LIFO). The app only touches things it created itself.

## Home screen and Settings page

The home screen keeps only what you use every day, top to bottom:

| Part | What is in it | See |
|---|---|---|
| **Header** | The app name and a **gear** button that opens the **Cài đặt** (Settings) page | below |
| **Kiểm tra** (Check) | The **Kết luận** (Verdict) card (with its main button and the **…** button), the **Chi tiết** (Details) section (results by group), the **Vẫn không vào được?** (Still can't get in?) checklist | [Check and suggestions](04-check-and-suggestions.md) |
| **Trạng thái** (Status) | The current-network line (with **Quên mạng này**, Forget this network), the two switches, the **TÊN MIỀN** (Domains) section | this page |
| **Window foot** | The **Tắt hết & khôi phục** (Turn all off & restore) button | [Turning off](#turning-off) |

Everything else is on the **Cài đặt** (Settings) page (the gear in the header). Click **← Quay lại** (Back) or press **Esc** to return to the home screen; banners still show at the top of that page too. **Mở LunaDNS** (Open LunaDNS) in the tray menu always takes you to the home screen, even if the window was last on the Settings page.

| Section of **Cài đặt** | What is in it | See |
|---|---|---|
| **Nâng cao** (Advanced) | Split point, delay, DoH server (only shown when the background service supports it) | [Advanced](05-advanced.md) |
| **Tự động** (Automatic) | The **Tự bật lại** (Turn back on) box, the **Nhớ cấu hình theo mạng** (Remember per network) box, the **Mạng đã lưu** (Saved networks) list | [Turn back on automatically](#turn-back-on-automatically-tự-bật-lại), [Saved networks](#saved-networks) |
| **Cập nhật** (Update) | The line *"Đang dùng LunaDNS x.y.z"* ("Using LunaDNS x.y.z"), **Kiểm tra cập nhật** (Check for updates), **Tự cập nhật danh sách tên miền** (Auto-update domain list) | [Install](01-install.md#upgrade), [Auto-update the domain list](#auto-update-the-domain-list) |
| **Gỡ & dọn** (Remove & clean up) | The **Tự chạy khi đăng nhập** (Start at sign-in) box, **Xoá mọi cấu hình theo mạng** (Delete all per-network configurations), **Gỡ khỏi máy** (Remove from this PC; Setup version, and macOS); the portable version also has a line telling you how to uninstall | [Start at sign-in](#start-at-sign-in), [Uninstall and cleanup](07-uninstall-and-cleanup.md) |
| **Chẩn đoán** (Diagnose) | **Tạo báo cáo chẩn đoán** (Create diagnostic report), **Mở thư mục log** (Open log folder) | [Command line](06-command-line.md#report) |

Banners (messages, new version, macOS background service) appear at the top of the window, **one at a time** by priority (errors > a new network that looks blocked > turn a feature back on > new version > ordinary messages). The rest are folded into a **+N thông báo** (+N notices) button that opens the list; close the banner on show and the next one comes up. The macOS background-service banner is the exception: it is always pinned on its own at the top.

## DNS routing (Định tuyến DNS)

- Starts a DoH stub at `127.0.0.1:53`, asks Cloudflare (`1.1.1.1`) first and Google (`8.8.8.8`) as a fallback; change the order in [Advanced](05-advanced.md). The DoH connection goes straight to the IP and does not ask the system DNS.
- **A DoH server that is blocked or slow:** when the server being asked has not answered after 0.5 seconds, the app asks the next one at the same time and takes whichever answer comes first. A server that fails, or loses to a server asked after it, rests for 5 minutes: meanwhile new names go straight to a healthy server. After 5 minutes the app tries the main server again. So if the ISP silently blocks `1.1.1.1`, new names are only about 0.5 seconds slower for the first few lookups, instead of 3 seconds for every name.
- The card shows the DoH server that answered last: *"Đang bật · DoH: Google (dự phòng)"* ("On · DoH: Google (fallback)") means the main server (usually Cloudflare) is not answering. Before the first lookup it only shows *"Đang bật"* (On).
- Adds **one NRPT rule** with display name "LunaDNS" and a Comment starting with `LunaDNS `, covering the domains of the **Steam** group (`steampowered.com`, `steamcommunity.com`, `steamstatic.com`, `steam-chat.com`, `steamusercontent.com`, `steamgames.com`, `steamcontent.com`, `steamserver.net`, `counter-strike.net`, `dota2.com`, `valvesoftware.com`, `s.team`; each name also covers its subdomains), pointing to `127.0.0.1`.
- Rules from other software (VPN, Tailscale…) are not changed or removed. If other software already routes DNS for these same domains, the app does not turn on and says *"Một phần mềm khác (VPN, Tailscale…) đang định tuyến DNS cho chính các tên miền này."* ("Other software (VPN, Tailscale…) is already routing DNS for these exact domains.")
- Port 53 busy error: *"Cổng DNS 53 trên 127.0.0.1 đang bị chương trình khác dùng."* ("DNS port 53 on 127.0.0.1 is being used by another program.")
- **Windows:** if another program's DNS rule already covers some of these domains, the app still turns on the rest and the card shows a yellow warning *"Bỏ qua N tên miền vì đã có luật DNS của phần mềm khác: …"* ("Skipped N domains because other software already has a DNS rule for them: …"). macOS does not have this warning yet.

## SNI proxy (Proxy SNI)

- Opens an HTTP CONNECT proxy on `127.0.0.1`, on the first free port in **18080–18090**. The proxy only accepts CONNECT to Steam domain names on port 443 and serves `/proxy.pac`.
- Sets `AutoConfigURL` (Internet Settings of the signed-in user) to `http://127.0.0.1:<port>/proxy.pac`. Only Steam domain names go through the proxy.
- Splits the TLS ClientHello packet at the split point chosen in Advanced (default: **after the first byte**).
- If the PC already has a PAC or a manual proxy, the app asks *"Thay cấu hình proxy hiện có?"* ("Replace the existing proxy settings?"). If you agree, the old settings are put back when you turn Proxy SNI off or quit. If you cancel, the switch does not change. If `AutoConfigURL` is in an unusual form, the app does not overwrite it.
- Names with several IPs: when the IP being connected has not connected after 1 second, the app also connects to the next IP at the same time (up to 3 IPs), so one silently blocked IP does not break the connection.
- Watchdog: if the proxy dies it is restarted on the same port; more than 3 failures in 1 minute and the feature turns itself off and tells you.
- Out of ports: *"Không còn cổng trống cho Proxy SNI."* ("No free port left for Proxy SNI.")

## Domains

The **TÊN MIỀN** (Domains) section lists the domain groups the two switches route. Each group shows how many domains it has; **Xem** (View) opens the list with a source column (*"Có sẵn"*, built in, or *"Bản cập nhật dd/MM"*, update of dd/MM). The list has three layers:

1. **Built in:** shipped with the app, always present.
2. **Update:** extra domains published by LunaDNS with a digital signature. The app only accepts a correctly signed file; this layer only **adds** domains to existing groups and never removes any. A group with extra domains shows *"N tên miền (M từ bản cập nhật)"* (N domains, M from the update).
3. **Tuỳ chỉnh (Custom):** domains you add yourself. Updates **never overwrite** this layer. A custom domain that is already in an enabled group shows a grey note *"Cũng có trong nhóm …"* (Also in group …).

### Auto-update the domain list

The **Tự cập nhật danh sách tên miền** (Auto-update domain list) row sits in **Settings → Cập nhật** (Update) and has a switch and an **Cập nhật ngay** (Update now) button. When it is on, the app checks for a new list 30 seconds after launch and every 24 hours (after a network error it retries in 1 hour). A new list is applied to the running switches first and saved only after that succeeds. Turning the switch off goes back to the built-in list and removes layer-2 domains from the running rules.

| Status line | Meaning |
|---|---|
| *Bản dd/MM · kiểm lúc HH:mm* | Using the update issued on dd/MM, last checked at HH:mm. |
| *Chưa tải bản nào* | No valid update yet; using the built-in list. |
| *Đang dùng danh sách có sẵn* | The switch is off; using the built-in list. |
| *Đã là bản mới nhất* / *Đã thêm N tên miền* | Result of **Cập nhật ngay**: already up to date / N domains added. |
| *Không tải được, thử lại sau* | Network error; the app retries on its own. |
| *Không kiểm được lúc HH:mm, giữ bản dd/MM* | The check failed; the existing update is kept (or *"dùng danh sách có sẵn"*, built-in list, if there is none). |
| *Chữ ký không hợp lệ, giữ bản cũ* | The downloaded file is damaged, wrongly signed or signed with an unknown key; it is ignored. |
| *Cần bản LunaDNS mới hơn để đọc danh sách này* | The list uses a format this app version cannot read. |
| *Không lưu được cài đặt, giữ như cũ* | The switch changed but settings.json could not be written; the app puts the previous configuration back. |
| *Không áp được bản dd/MM, xem Chẩn đoán* | Applying it to the running switches failed; the old configuration stays. **Chẩn đoán** (Diagnostics) has a "Danh sách tên miền cập nhật" block. |

## Turn back on automatically (Tự bật lại)

The app remembers which of the two switches you left on and turns them back on by itself:

- **Windows:** when the app opens (after it undoes anything left over from the last run). The box reads *"Tự bật lại khi mở LunaDNS"* ("Turn back on when LunaDNS opens").
- **macOS:** when the background service starts, that is after a restart or after **Cài lại dịch vụ nền** (Reinstall background service), even before you open the app. The box reads *"Tự bật lại sau khi khởi động máy hoặc cài lại dịch vụ nền"* ("Turn back on after a restart or a background service reinstall"). See [macOS](09-macos.md#background-service-recommended).

The box sits right under the two switches and is **on** by default. What is remembered:

- Flipping a switch on or off, **Áp dụng đề xuất** (Apply suggestions), **Tìm cấu hình hợp mạng** (Find settings that suit your network): the state right after that action.
- **Tắt hết & khôi phục** (Turn all off & restore), **Thoát & khôi phục** (Quit & restore; on macOS also Cmd+Q and Quit in the Dock): nothing is turned back on next time.
- Signing out, shutting down, a feature stopping itself after repeated errors: still remembered, turned back on next time.

Turning back on **never overrides an existing proxy/PAC** on the machine, even if you agreed to it last time. PUBG mode is never turned back on.

When a feature you left on is now off (the box is off, turning back on failed, the machine uses a proxy/PAC, the feature stopped itself…), a band at the top of the window says *"Định tuyến DNS đang tắt dù lần trước bạn để bật."* ("DNS routing is off although you left it on last time.") with the reason and a **Bật lại** (Turn back on) button. The button works like flipping the switch by hand (including the proxy override question). Click **×** to hide the band until the set of missing features changes.

## Remember per network (Nhớ cấu hình theo mạng)

When a configuration gets Steam through (after **Tìm cấu hình hợp mạng** (Find settings that suit your network), or a **Kiểm tra** (Check) that passes), LunaDNS remembers it for the network you are on, recognised by your router. When you come back to that network, it switches to the saved configuration by itself. On a network it has not seen, it runs a quiet check and, if Steam looks blocked, shows a band *"Mạng mới có vẻ chặn Steam."* ("The new network seems to block Steam.") with **Tìm cấu hình hợp mạng**. This only happens while at least one of the two switches is on.

The Status zone on the home screen shows the current network and whether a configuration is saved for it. Nothing is sent anywhere; profiles live in `profiles.json` next to `settings.json`. **Quên mạng này** (Forget this network) in the Status zone and **Xoá mọi cấu hình theo mạng** (Delete all per-network configurations) in **Settings → Gỡ & dọn** delete them; Quit & restore keeps them, because they are not system changes. Untick **Nhớ cấu hình theo mạng** (Remember per network), in **Settings → Tự động**, under Turn back on, to stop it.

### Network not connected yet (captive portal)

Coffee-shop, hotel and airport Wi-Fi often makes you sign in on a web page before the Internet works. Steam failing then means the network is not connected yet, not that it is blocked. The app tries a few public connectivity-check addresses (Microsoft, Google, Apple): if they redirect to a sign-in page or cannot be reached, the app does **not** mark a saved configuration as broken and does **not** show the *"Mạng mới có vẻ chặn Steam."* banner. It shows *"Mạng chưa thông (cần đăng nhập Wi-Fi?)"* ("Network not connected yet (sign in to the Wi-Fi?)") and re-checks after 30 seconds, then less and less often, up to once every 10 minutes (it stops when you change network). One correct answer is enough to count the network as connected, so blocking ads with Pi-hole does not break this. After signing in to the Wi-Fi, click **Kiểm tra** (Check) if you do not want to wait.

### Saved networks

The **Tự động** section of **Settings** has a **Mạng đã lưu** (Saved networks) list: each row shows the network name, when it was last used, and the DoH server and split type of the remembered configuration, with a **Quên** (Forget) button that deletes just that network. **Xoá mọi cấu hình theo mạng** clears the whole list. While **Nhớ cấu hình theo mạng** is on and the current network already has a profile, manual changes in [Advanced](05-advanced.md) (Settings page) update that profile too, so switching networks back and forth does not re-apply an old configuration.

### Start at sign-in

The **Tự chạy khi đăng nhập** box in **Settings → Gỡ & dọn** is off by default. When on, LunaDNS opens to the tray each time you sign in (see [System tray](02-running-as-admin.md#system-tray)). The box reads its state from the system and does not store its own: on Windows it is the per-user `\LunaDNS\Autostart-<SID>` task; on macOS it is the file `~/Library/LaunchAgents/vn.lunavo.lunadns.app.plist`, created with user rights and no admin password. Turning the box off deletes that task/file; `--uninstall` (the Windows uninstaller) and the **Gỡ khỏi máy** button on macOS delete it too. If the app has moved, the box reports the old path and offers a **Sửa đường dẫn** (Fix path) button. On macOS, LunaDNS.app must be in the Applications folder before the box can be turned on.
## System notifications

When the window is hidden, minimised or not the active window, LunaDNS sends a system notification (Windows: a toast; macOS: Notification Center) in two cases: *"LunaDNS đã tự tắt một tính năng"* ("LunaDNS turned a feature off by itself": the feature kept failing and stopped; *"LunaDNS không tự bật lại được"*, "LunaDNS could not turn it back on", when turning a feature back on at start-up fails) and *"Mạng mới có vẻ chặn Steam"* ("The new network seems to block Steam", with *"LunaDNS chưa kết nối được Steam qua mạng này."*, "LunaDNS could not reach Steam on this network yet."). Each kind at most once in 10 minutes. Clicking a notification does **not** open the app: open LunaDNS from the tray. If the window is open and in use, you only get the banner as before. On macOS the notification is sent through "Script Editor"/`osascript`, so allow notifications for that entry in System Settings.

## Quit-Steam reminder after the first turn-on

The first time a switch is turned on successfully, a banner at the top of the window says *"Thoát hẳn Steam (khay Steam → Exit) rồi mở lại để Steam dùng đường mới."* ("Quit Steam completely (Steam tray icon → Exit) and reopen it so Steam uses the new path."). A running Steam keeps its old connections, so quit it completely (right-click the Steam tray icon → **Exit**; macOS: ⌘Q) and reopen it; the **Mở Steam** (Open Steam) button on the banner helps with the second step. The banner shows only once.

## PUBG mode: not supported

LunaDNS currently **does not support PUBG**; the interface has no switch or check box for PUBG. If the hosts file still has `# LunaDNS` lines from an old test build, "Tắt hết & khôi phục" (Turn all off & restore) or `--cleanup` will undo them.

## SNI proxy overload warning

When the proxy has refused connections in the last 60 seconds (too many at once), the SNI proxy card shows an extra yellow line, *"Proxy SNI đang quá tải: một số kết nối đã đi thẳng, không qua LunaDNS (PAC có DIRECT dự phòng)."* ("The SNI proxy is overloaded: some connections went direct, not through LunaDNS (the PAC has a DIRECT fallback)."). Those refused connections go straight out thanks to the DIRECT fallback in the PAC, so they are not split: on an SNI-filtering network those connections may be blocked (half-loaded pages, missing images). The line hides itself after 60 seconds with no refused connection. If it keeps coming back, see [Troubleshooting](08-troubleshooting.md).

## Turning off

- Flip a switch off: undoes that feature's part. If the undo fails, the service **keeps running**, the entry stays in the journal, and the message *"Một số thay đổi chưa hoàn tác được…"* ("Some changes could not be undone…") appears; turn it off again to retry.
- **Tắt hết & khôi phục** (Turn all off & restore; at the foot of the home screen, or the tray menu): turns off every switch and puts the network settings back as before (*"Đã tắt hết và trả lại cấu hình mạng như trước."*, "Everything is off and the network settings are back as before."). Next time the app does not [turn anything back on](#turn-back-on-automatically-tự-bật-lại).
- A feature that keeps failing stops by itself and says *"… gặp lỗi lặp lại nên đã được tắt."* ("… kept failing, so it was turned off.")
