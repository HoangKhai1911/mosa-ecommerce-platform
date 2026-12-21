# Mở MOSA ra internet từ laptop (Caddy + Cloudflare Tunnel, miễn phí)

Dùng khi cần cho người ở xa xem demo (thầy cô, hội đồng) mà không thuê máy chủ. MOSA vẫn chạy trên laptop như buổi bảo vệ, thêm hai thành phần phía trước:

```
Internet ──► Cloudflare (HTTPS) ──► cloudflared ──► Caddy 127.0.0.1:8088 ──► Web 3000 ──► /proxy-api ──► API 3001 ──► SQL Server
```

- **Caddy** vẫn là reverse proxy như trong báo cáo (chuyển yêu cầu, nén gzip, ẩn header `Server`). Cấu hình ở `deploy/laptop/Caddyfile.laptop`; bản cho máy chủ thật vẫn là `deploy/vps/Caddyfile`.
- **Khác với máy chủ thật:** ở cách này chứng chỉ HTTPS do **Cloudflare** cấp, không phải Caddy tự xin Let's Encrypt, nên Caddy chỉ nghe HTTP trên máy bạn (127.0.0.1).
- Chỉ truy cập được **khi laptop đang bật, có mạng và script đang chạy**.

## 1. Chuẩn bị một lần

1. Chép các file của patch vào dự án, rồi chạy demo bình thường **một lần với `-Build`** để lấy mã mới nhất:
   ```powershell
   .\deploy\laptop\start-demo.ps1 -Build
   .\deploy\laptop\stop-demo.ps1
   ```
2. Cài hai công cụ (PowerShell, `winget` có sẵn trên Windows 10/11):
   ```powershell
   winget install --id CaddyServer.Caddy -e
   winget install --id Cloudflare.cloudflared -e
   ```
   **Đóng cửa sổ PowerShell và mở lại**, rồi kiểm tra: `caddy version` và `cloudflared --version` đều in ra số phiên bản.
3. **Trước khi mở ra ngoài, đổi mật khẩu** quản trị nền tảng và các tài khoản demo (nhân viên, khách mua thử) sang mật khẩu mạnh, vì ai có địa chỉ đều thấy trang đăng nhập. Mật khẩu mặc định trong `demo.env.example` chỉ để chạy trên máy.

## 2. Chạy nhanh: địa chỉ ngẫu nhiên, không cần tài khoản

```powershell
.\deploy\laptop\start-public.ps1
```

Script mở Caddy, mở tunnel, khởi động MOSA rồi in địa chỉ dạng `https://xxxx-xxxx.trycloudflare.com`. Gửi địa chỉ đó cho người xem. Kiểm tra bằng điện thoại **tắt Wi-Fi, dùng 4G** để chắc là truy cập được từ ngoài.

Dừng: `.\deploy\laptop\stop-public.ps1`.

Cần biết:
- Địa chỉ **đổi mỗi lần chạy**; Cloudflare nói rõ <https://developers.cloudflare.com/cloudflare-one/networks/connectors/cloudflare-tunnel/do-more-with-tunnels/trycloudflare/> rằng không cam kết thời gian hoạt động cho loại này. Hợp để thử và để người xem vào xem trong một phiên.
- Giới hạn của Quick Tunnel: tối đa 200 yêu cầu đồng thời và không hỗ trợ Server-Sent Events. MOSA không dùng SSE (đã kiểm tra mã), nên không ảnh hưởng.
- Link trong email (xác minh tài khoản, mời nhân viên) trỏ đúng địa chỉ này, vì script truyền địa chỉ cho API khi khởi động.
- Sau khi áp dụng patch mới, chạy `start-public.ps1 -Build`.

## 3. Dùng tên miền `mosa-shop.id.vn` (tùy chọn, địa chỉ cố định)

Cần tài khoản Cloudflare miễn phí và chuyển DNS của tên miền sang Cloudflare. Bạn tự làm các bước đăng ký và đổi nameserver; không gửi token cho ai.

1. Tạo tài khoản Cloudflare (miễn phí), chọn **Add a domain**, nhập `mosa-shop.id.vn`, chọn gói **Free**.
2. Cloudflare đưa hai nameserver. Vào trang quản lý tên miền của bạn, **thay nameserver** bằng hai cái đó. Chờ Cloudflare báo domain **Active** (vài phút đến vài giờ). Nhà đăng ký phải cho đổi nameserver (đa số có).
3. Trong Cloudflare vào **Zero Trust → Networks → Tunnels → Create a tunnel → Cloudflared** (tên menu có thể khác đôi chút tùy giao diện hiện tại; tìm mục Tunnels), đặt tên `mosa-laptop`, chọn Windows. Trang hiện một lệnh dài có chuỗi **token** (chuỗi rất dài sau `service install` hoặc `--token`). **Chỉ sao chép token**, không chạy lệnh cài dịch vụ đó. Nếu Cloudflare đòi thẻ ở bước này, dừng lại và dùng mục 2.
4. Ở bước **Public Hostname** nhập: Subdomain để trống, Domain `mosa-shop.id.vn`, Service Type **HTTP**, URL `localhost:8088`. Lưu.
5. Mở `deploy\laptop\demo.env` (file này git bỏ qua) và thêm hai dòng:
   ```
   CF_TUNNEL_TOKEN=<dán token>
   PUBLIC_URL=https://mosa-shop.id.vn
   ```
6. Chạy `.\deploy\laptop\start-public.ps1`. Lần này script dùng tên miền của bạn; mở `https://mosa-shop.id.vn` trên điện thoại 4G để kiểm tra.

## 4. Khi có sự cố

| Triệu chứng | Cách xử lý |
|---|---|
| `'caddy' was not found` | Chưa cài hoặc chưa mở PowerShell mới sau khi cài (mục 1). |
| `Port 8088 is already in use` / `seems to be running already` | Nếu là Caddy còn sót từ lần chạy trước: `.\deploy\laptop\stop-public.ps1`, rồi chạy lại. Nếu chương trình khác đang dùng cổng: `.\deploy\laptop\start-public.ps1 -CaddyPort 8090` (khi dùng tên miền, nhớ đổi URL trong Public Hostname của Cloudflare thành `localhost:8090`). |
| `cloudflared did not print an address` | Mở `deploy\laptop\out\cloudflared.log`. Nếu thư mục `%USERPROFILE%\.cloudflared` có `config.yml` (hoặc `config.yaml`), đổi tên file đó tạm thời vì Quick Tunnel không chạy khi có file này. |
| Địa chỉ báo lỗi 502 | Caddy không nối được web: xem cửa sổ Caddy (thu nhỏ ở thanh taskbar) và chắc là cửa sổ web đang chạy. |
| Địa chỉ chưa mở được ngay | Chờ khoảng một phút. Thử bằng điện thoại 4G vì DNS trên máy bạn có thể còn nhớ kết quả cũ. |
| Chat AI không trả lời | Giống khi demo thường: cần Internet và khóa Gemini trong `demo.env` (xem `DEPLOY-LAPTOP.md`). |

## 5. An toàn

- Chỉ mở khi cần cho người xem, và **chạy `stop-public.ps1` ngay khi xong**.
- Chỉ để **dữ liệu demo** trong cơ sở dữ liệu lúc đang mở; dùng bản golden (`snapshot.ps1 -Restore`).
- Next.js 14 hiện còn cảnh báo bảo mật chưa xử lý và token lưu ở localStorage (xem `BACKLOG.md`), nên đây là cách chạy cho buổi xem, không phải để vận hành lâu dài.
- Không đăng địa chỉ công khai lên mạng xã hội; không gửi `CF_TUNNEL_TOKEN` hay `demo.env` cho ai.

## 6. Ghi vào báo cáo thế nào

Gợi ý một câu cho phần triển khai: *"For the public demonstration the same reverse proxy (Caddy) runs on the presenter's laptop and is reached through a Cloudflare Tunnel; HTTPS is terminated by Cloudflare, whereas the server deployment of Section 3.8 lets Caddy obtain and renew its own certificates."* Nhờ mình nếu bạn muốn chèn đoạn này vào tài liệu.
