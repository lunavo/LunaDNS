# 4. Check and Apply suggestions

<sub>[Tiếng Việt](../04-kiem-tra-va-de-xuat.md)</sub>

## Check (Kiểm tra)

The **Kiểm tra** (Check) zone is at the top of the window (below any banner). Its first item is the **Kết luận** (Verdict) card: one sentence about Steam and one main button. It replaces the status pill that used to sit at the top of the window; the tray icon still follows the number of switches on, as before. The **…** (*Thêm thao tác*, More actions) button on the card holds **Kiểm tra lại** (Check again), **Áp dụng đề xuất** (Apply suggestions), **Tìm cấu hình hợp mạng** (Find a configuration that works), **Chẩn đoán** (Diagnose; writes a report to the `reports` folder, see [Command line](06-command-line.md#report)) and **Mở thư mục log** (Open log folder). The [Advanced](05-advanced.md) section is on the **Cài đặt** (Settings) page (gear in the header).

The **Kiểm tra** button (it also runs by itself when the app opens) tries sample hosts over the **original** network path, not through LunaDNS:

- Steam: `store.steampowered.com`, `steamcommunity.com`, `api.steampowered.com`, `cdn.akamai.steamstatic.com`, `s.team`

### The Verdict card (Kết luận)

| The card says | Meaning | Main button |
|---|---|---|
| Chưa kiểm tra mạng này (Not checked on this network yet) | No result for the current network (app just opened, or the network just changed) | Kiểm tra |
| Đang kiểm tra… / Đang thử… (Checking… / Trying…) | Running | Dừng (Stop; only while searching for a configuration) |
| Mạng chưa thông. Đăng nhập Wi-Fi rồi kiểm lại (Network not connected. Sign in to the Wi-Fi, then check again) | Wi-Fi still wants a sign-in, or no connection | Kiểm tra |
| Steam không bị chặn trên mạng này (Steam is not blocked on this network) | The original path works, nothing needs turning on | Vẫn không vào được? (Still can't get in?) |
| Steam bị chặn (DNS / lọc SNI) (Steam is blocked: DNS / SNI filtering) | A measure for Steam is still off | Áp dụng đề xuất |
| Đã thử qua LunaDNS: Steam thông (Tried through LunaDNS: Steam gets through) | A switch is on and the through-LunaDNS test passed | Vẫn không vào được? |
| Đã bật nhưng Steam còn kẹt: *reason* (On, but Steam is still stuck) | A switch is on but the through-LunaDNS test failed (see below) | Tìm cấu hình hợp mạng (for the SNI-filtering reason: Bật Proxy SNI, Turn on SNI proxy) |
| Đã bật; chưa xác minh được đường qua Proxy SNI (dịch vụ nền không báo cổng proxy) (On; the path through the SNI proxy could not be verified: the background service does not report the proxy port) | macOS with an old background service: the DNS part was tested, the proxy part could not be | Vẫn không vào được? |
| Nhóm Steam đang tắt trong Tên miền: LunaDNS không định tuyến Steam (The Steam group is off in Domains: LunaDNS does not route Steam) | A switch is on but the Steam group is not in the routed list | (none) |
| Cần xử lý: *feature* lỗi (Needs attention: *feature* failed) | A feature is in error | Bật lại (Turn back on; turning on failed) or Thử lại (Retry; turning off failed, so it turns off again) |
| Không vào được Steam từ mạng này, kể cả khi né chặn (Cannot reach Steam from this network even when bypassing) | Nothing left to turn on; the network may be down or the server under maintenance | Vẫn không vào được? |

The "still stuck" reasons: *DNS chưa đi qua LunaDNS (VPN, Tailscale hoặc file hosts đang đè)* (DNS is not going through LunaDNS: a VPN, Tailscale or the hosts file is overriding it), *không nối được Steam qua Proxy SNI* (cannot reach Steam through the SNI proxy), *Proxy SNI đang quá tải* (the SNI proxy is overloaded; see [SNI proxy overload warning](03-switches.md#sni-proxy-overload-warning)), or *mạng lọc SNI, cần bật thêm Proxy SNI* (the network filters SNI, turn on the SNI proxy too: only DNS routing is on and a plain TLS handshake is cut; the main button is then **Bật Proxy SNI**).

**The "through LunaDNS" test.** When a switch is on, the app also tests the path **through LunaDNS** for the **Steam** group only (other groups do not get this test): it asks the system's DNS (when DNS routing is on), does a plain TLS handshake to that IP (when the SNI proxy is off), and does a TLS handshake through the local proxy (when the SNI proxy is on). An IP that differs from the DoH server's (rotating CDN), or a DoH server that does not answer, is not treated as "DNS is not going through LunaDNS". It takes 8 seconds at most. It runs after a switch is turned on/off, after Apply suggestions, after Find a configuration, after changing the split method/DoH server, **after a network change**, and every time you click **Kiểm tra**; it does **not** run on a timer, and a new run cancels the one still running. The card only says "tried through LunaDNS"; it does not promise Steam will load, so open Steam for real.

**A network change** clears the old result: the card goes back to *"Chưa kiểm tra mạng này"* until the next check.

### Details (Chi tiết)

Under the card there is a collapsed **Chi tiết** (Details) section. Open it to see the result for each group (`Steam: …`) with the time of the check, and the hosts-file warning if there is one (see below). Groups outside Steam keep their own status in the **Tên miền** (Domains) section and are not mixed into the Steam sentence.

Each host gets one verdict:

| Verdict | Meaning | Suggested measure |
|---|---|---|
| Bình thường (Normal) | Reachable | none |
| DNS bị chặn (DNS blocked) | The provider's DNS gives a wrong answer (poisoning) | Định tuyến DNS (DNS routing) |
| Bị lọc SNI (SNI filtered) | DNS is correct but the TLS handshake is cut | Định tuyến DNS + Proxy SNI (DNS routing + SNI proxy) |
| Không vào được (Unreachable) | Cannot be reached even when the blocking is bypassed | none (the network may be down or the server under maintenance) |

On failure there is the message *"Không chạy được kiểm tra…"* ("Could not run the check…"), with details in the log. When the through-LunaDNS test passes and the measure for that kind of block is on, the Steam line reads *"Đường gốc bị chặn, qua LunaDNS thì thông"* (original path blocked, through LunaDNS it works) instead of "Bị lọc SNI".

> **Note:** the original-path line still measures the original network. Read the Verdict card, then try opening Steam for real.

A network that is not connected yet (Wi-Fi still asking you to sign in, or no connection) is not treated as "blocking Steam": the app shows *"Mạng chưa thông (cần đăng nhập Wi-Fi?)"* and re-checks later; see [Network not connected yet](03-switches.md#network-not-connected-yet-captive-portal). When a host gets any result other than Bình thường (Normal), the app runs that connectivity check too.

### Still can't get in? (Vẫn không vào được?)

This button opens a short checklist under the card; go through it in order:

1. **Quit Steam completely** (right-click the Steam tray icon → Exit; on macOS Steam → Quit Steam) and open it again: a running Steam keeps its old connections.
2. **Bật cả hai** (Turn on both): turns on DNS routing and the SNI proxy, because Steam may be blocked somewhere Kiểm tra does not measure (CM servers, IPv6). It asks for the same confirmation as turning them on by hand.
3. **Find a configuration that works.**
4. **Hosts file** (shown only when odd lines are found, see below) with an **Mở thư mục hosts** (Open hosts folder) button.
5. **Diagnose**: create a report and attach it when asking for support.

### Hosts-file warning

Many old guides tell you to paste Steam IPs into the hosts file. The OS reads hosts **before** LunaDNS's DNS rule, so LunaDNS cannot override it, and a dead old IP leaves Steam stuck. On Check (and when you open "Vẫn không vào được?"), the app **only reads** the hosts file; if it finds lines other software added for a routed domain, it shows a warning in **Chi tiết** and as step 4: *"File hosts có N dòng đè tên miền đang định tuyến (…): các tên này không đi qua LunaDNS."* (The hosts file has N lines overriding routed domains: these names do not go through LunaDNS.) LunaDNS **never edits** your hosts file: **Mở thư mục hosts** opens the folder so you can delete the lines you do not need. Lines LunaDNS added itself are not counted.

## Apply suggestions (Áp dụng đề xuất)

The **Áp dụng đề xuất** (Apply suggestions) button is the main button of the Verdict card while a measure **for Steam** is still off (it is always in the **…** menu). Click it and the app turns on the missing switches (Định tuyến DNS and/or Proxy SNI). When there is nothing left to do, it says *"Các biện pháp đề xuất cho Steam đều đang bật."* ("The suggested measures for Steam are all on.")

- If the PC already has its own proxy, the box asking to replace the proxy settings still appears, as when you turn it on by hand.
- If nothing looks blocked: *"Không thấy bị chặn. Không cần bật gì."* ("Nothing looks blocked. There is nothing to turn on.")

## Find a configuration that works (Tìm cấu hình hợp mạng)

Hosts **outside Steam** that your network cannot reach in both of the first two probes are skipped when choosing a configuration; if Steam gets through, it counts as found, and the app says *"Bỏ qua N tên miền không vào được: …"* ("Skipped N unreachable domains: …").

The **Find a configuration that works** button looks for a setup that works on your network:

- It measures the DoH servers, then checks the 4 Steam hosts.
- If they are still blocked, it tries up to 8 combinations of cut point, record splitting and a 0/10 ms delay, starting with the one in use. It stops at the first one that lets all 4 hosts through.
- When it finds one, the app **saves it automatically** and turns on DNS routing and/or the SNI proxy if needed, without asking.
- Press **Stop** (or close the window) during the search and nothing changes. A search takes 60 seconds at most.
- On Windows, the result shows in the **Advanced** section (Settings page) and you can still edit it by hand.
- While it runs, the Check, Apply suggestions and Measure buttons are disabled.
