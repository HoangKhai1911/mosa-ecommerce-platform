# Hướng dẫn đưa MOSA lên mạng với tên miền riêng (VPS + Docker + HTTPS tự động)

Mục tiêu: truy cập **https://mosa-shop.id.vn** từ bất kỳ đâu (điện thoại, máy hội đồng), có ổ khóa HTTPS, dữ liệu demo giống trên laptop.

Kiến trúc trên **một** máy chủ Linux (VPS), chạy bằng Docker Compose:

```
Internet ──► Caddy (cổng 80/443, tự xin và tự gia hạn chứng chỉ Let's Encrypt)
               ├── /api/*  ──► API .NET 8 ──► SQL Server 2022 Express (không mở ra internet)
               └── còn lại ──► Web Next.js
```

- Một tên miền là đủ: cửa hàng nằm ở đường dẫn `/s/<slug>` nên **không cần** tên miền con hay chứng chỉ wildcard.
- Cơ sở dữ liệu không mở cổng ra ngoài; chỉ cổng 22 (SSH), 80, 443 được mở.
- Ảnh sản phẩm và giấy tờ KYB nằm trong volume Docker `mosa_storage`; dữ liệu SQL nằm trong volume `mosa_sqldata`.

## Những việc chỉ bạn làm được (mình không thể làm thay)

Mua tên miền, thuê VPS, thanh toán, xác thực danh tính chủ tên miền, nhập mật khẩu và khóa API là việc của chủ tài khoản. Mình đã chuẩn bị mọi file và script; các bước dưới đây ghi rõ bước nào của bạn, bước nào chạy lệnh.

| # | Việc | Ai làm | Thời gian |
|---|------|--------|-----------|
| 1 | Mua tên miền | Bạn | 10 phút + chờ duyệt hồ sơ (thường vài giờ đến 1–2 ngày với `.vn`) |
| 2 | Thuê VPS | Bạn | 10 phút |
| 3 | Trỏ DNS | Bạn | 5 phút + chờ lan truyền |
| 4 | Đóng gói và tải mã nguồn lên | Bạn chạy lệnh | 10 phút |
| 5 | Chạy script cài đặt | Bạn chạy lệnh | 15–25 phút (lần đầu build lâu) |
| 6 | Chuyển dữ liệu demo từ laptop | Bạn chạy lệnh | 10 phút |
| 7 | Kiểm tra và bảo mật | Bạn + mình kiểm tra từ bên ngoài | 15 phút |

---

## Bước 1. Mua tên miền

1. Vào trang của một **nhà đăng ký tên miền .vn** (danh sách nhà đăng ký được công bố trên trang của VNNIC). Các nhà cung cấp quen thuộc: Mắt Bão, PA Vietnam, iNET, Tenten, BKNS, Nhân Hòa, Vietnix, AZDIGI… Chọn nơi có giao diện đăng ký trực tuyến và hỗ trợ DNS cho phép tự thêm bản ghi A.
2. Tên miền của dự án là **`mosa-shop.id.vn`** (đã đăng ký xong, nên bước này bạn chỉ cần vào trang quản lý của nhà đăng ký để dùng). Nếu sau này đổi sang tên khác, nhớ nhập đúng tên đó ở `DOMAIN` trong Bước 5.
3. Đăng ký cho **cá nhân**. Tên miền `.vn` bắt buộc xác thực chủ thể (CCCD gắn chip, thường qua eKYC bằng điện thoại, hoặc tải ảnh giấy tờ). Chủ tên miền phải đúng người, đúng thông tin, vì sai thông tin rất khó sửa sau này.
4. Phí: gồm lệ phí đăng ký một lần cộng phí duy trì hằng năm, mỗi nhà đăng ký bán giá khác nhau (thường vài trăm nghìn đồng mỗi năm với `.vn`/`.com.vn`). Xem bảng giá của nhà bạn chọn trước khi thanh toán.
5. Lưu ý chính sách ưu đãi: từ 1/1/2027, theo Thông tư 149/2026/TT-BTC, công dân từ 18 đến 23 tuổi được miễn lệ phí đăng ký và phí duy trì tên miền `id.vn` trong 3 năm. Đó là đuôi `.id.vn`, không phải `.vn` thường, và chỉ áp dụng từ năm 2027. Nếu đi theo hướng này, `DOMAIN` sẽ là `mosa.id.vn` hoặc tên bạn chọn.
6. Sau khi hồ sơ được duyệt, vào trang quản lý DNS của nhà đăng ký (có thể gọi là "Quản lý DNS", "Bản ghi", "DNS records").

> Với đề tài tốt nghiệp chỉ để demo, không cần đăng ký website thương mại điện tử với Bộ Công Thương. Nếu sau này bán hàng thật thì phải làm thủ tục thông báo/đăng ký website TMĐT theo quy định.

## Bước 2. Thuê VPS

Cấu hình tối thiểu: **Ubuntu 22.04 hoặc 24.04, 2 vCPU, 4 GB RAM, 40 GB ổ SSD**. 4 GB là mức thấp nhất vì SQL Server, bước build Next.js và .NET đều tốn bộ nhớ (script sẽ tự tạo thêm 2 GB swap để an toàn).

- Chọn trung tâm dữ liệu ở Việt Nam (TP.HCM hoặc Hà Nội) để người xem trong nước truy cập nhanh. Các nhà cung cấp thường được nhắc tới: Vietnix, AZDIGI, BKNS, VinaHost, ZoneCloud. Giá tham khảo tháng 7/2026 cho gói 4 GB RAM khoảng 200.000–380.000 đồng mỗi tháng, bạn cần xem lại giá hiện tại.
- Chọn hệ điều hành **Ubuntu Server** (không chọn Windows, không chọn gói có sẵn WordPress/cPanel).
- Nhà cung cấp sẽ gửi cho bạn: **địa chỉ IP**, tài khoản `root` và mật khẩu (hoặc cho tải khóa SSH). Ghi lại IP, ví dụ `203.0.113.10`.
- Nếu trang quản trị của VPS có tường lửa (firewall/security group), mở các cổng **22, 80, 443 (TCP)** và **443 (UDP)**.

Chạy một dự án thesis 1–2 tháng là đủ; không cần mua trả trước nhiều năm. Có thể thuê theo tháng.

## Bước 3. Trỏ tên miền về VPS (DNS)

Trong trang quản lý DNS của nhà đăng ký, tạo hai bản ghi:

| Loại | Tên (Host) | Giá trị | TTL |
|------|------------|---------|-----|
| A | `@` (hoặc để trống) | IP của VPS | 300 hoặc mặc định |
| A | `www` | IP của VPS | 300 hoặc mặc định |

Xóa các bản ghi A/AAAA mặc định của nhà đăng ký (trang "đang xây dựng") nếu có. Nếu DNS đặt ở Cloudflare, để các bản ghi ở chế độ **DNS only** (đám mây xám) cho đến khi HTTPS chạy ổn.

Kiểm tra trên Windows (PowerShell), chờ đến khi hiện đúng IP của VPS:

```powershell
nslookup mosa-shop.id.vn
nslookup www.mosa-shop.id.vn
```

Thường mất vài phút, đôi khi đến vài giờ. **Không chạy Bước 5 trước khi DNS đúng**, vì Let's Encrypt sẽ không cấp chứng chỉ được và có giới hạn số lần thử.

## Bước 4. Đóng gói và tải mã nguồn lên VPS

Trên laptop (PowerShell, trong thư mục dự án `A:\ecom-platform-phase2`; **đã ghi đè patch 29 này lên dự án**):

```powershell
powershell -ExecutionPolicy Bypass -File deploy\vps\scripts\pack.ps1
```

Script tạo `mosa-deploy.zip` (loại `node_modules`, `.next`, `bin`, `obj`, ảnh, `demo.env`, file `.bak`, mật khẩu). Sau đó:

```powershell
ssh root@IP_VPS "mkdir -p /opt/mosa && apt-get update -y && apt-get install -y unzip"
scp mosa-deploy.zip root@IP_VPS:/opt/mosa/
```

Lần kết nối đầu tiên SSH hỏi "Are you sure you want to continue connecting": gõ `yes`, rồi nhập mật khẩu root nhà cung cấp gửi. (Windows 10/11 có sẵn `ssh` và `scp`.)

## Bước 5. Cài đặt trên VPS

Đăng nhập VPS:

```powershell
ssh root@IP_VPS
```

Trên VPS chạy lần lượt:

```bash
cd /opt/mosa
unzip -oq mosa-deploy.zip
sed -i 's/\r$//' deploy/vps/scripts/*.sh deploy/vps/.env.example scripts/smoke.sh   # phòng file bị đổi kiểu xuống dòng của Windows
bash deploy/vps/scripts/bootstrap-server.sh     # cài Docker, tường lửa, swap (chạy một lần)
cd deploy/vps
bash scripts/make-env.sh                        # hỏi vài câu và tự tạo mọi khóa bí mật
bash scripts/deploy.sh                          # build, tạo CSDL, bật dịch vụ, kiểm tra HTTPS
```

`make-env.sh` hỏi:

- Tên miền (mặc định `mosa-shop.id.vn`; nhập đúng tên bạn mua).
- Email của bạn (Let's Encrypt gửi cảnh báo khi chứng chỉ sắp hết hạn).
- Email quản trị nền tảng và **mật khẩu quản trị mới, ít nhất 12 ký tự**. Mật khẩu gõ ẩn, chỉ nằm trong file `.env` (quyền 600) trên VPS. **Không dùng lại mật khẩu của laptop.** Đừng gửi mật khẩu này cho mình.
- Khóa API Gemini cho trợ lý AI (lấy ở Google AI Studio; có thể bỏ trống rồi thêm sau). Nếu dùng khóa riêng cho server, bạn nên tạo một khóa mới thay vì dùng chung khóa đã dùng trên laptop.
- Có cấu hình gửi email không (Gmail + mật khẩu ứng dụng 16 ký tự; bỏ trống thì email xác nhận chỉ ghi vào log).

Mật khẩu SQL Server, khóa JWT và khóa mã hóa `SECRETS_KEY` được tự sinh ngẫu nhiên. Bạn **phải sao lưu `SECRETS_KEY`** (mở `.env` bằng `nano .env`, chép dòng đó vào nơi riêng tư như trình quản lý mật khẩu; không gửi qua chat). Mất khóa này thì thông tin cổng thanh toán đã lưu của các cửa hàng không giải mã được (hiện dự án chỉ dùng COD nên rủi ro thấp).

Khi `deploy.sh` in `Done: https://mosa-shop.id.vn is up.` là xong phần hạ tầng. Mở trình duyệt vào `https://mosa-shop.id.vn`: trang chủ MOSA hiện ra với ổ khóa, và `https://mosa-shop.id.vn/api/health` trả về trạng thái ổn.

Lúc này CSDL còn **trống** (chỉ có tài khoản quản trị nền tảng bạn vừa tạo). Làm tiếp Bước 6 để đưa dữ liệu demo lên.

## Bước 6. Chuyển dữ liệu demo từ laptop lên VPS

Dùng lại bản "golden" của laptop (dữ liệu đã chuẩn bị sẵn cho buổi demo).

1. Trên laptop, dừng ứng dụng rồi lưu snapshot (PowerShell, trong thư mục dự án):

   ```powershell
   deploy\laptop\stop-demo.ps1
   deploy\laptop\snapshot.ps1 -Save
   ```

   Kết quả: file `.bak` nằm trong thư mục Backup của SQL Server (script in ra đường dẫn đầy đủ, thường dạng `C:\Program Files\Microsoft SQL Server\MSSQL16.SQLEXPRESS\MSSQL\Backup\mosa_golden.bak`) và file ảnh `deploy\laptop\snapshots\mosa_golden_photos.zip`.

2. Tải hai file lên VPS (đổi đường dẫn `.bak` theo máy bạn; dùng dấu ngoặc kép vì đường dẫn có dấu cách):

   ```powershell
   scp "C:\Program Files\Microsoft SQL Server\MSSQL16.SQLEXPRESS\MSSQL\Backup\mosa_golden.bak" root@IP_VPS:/opt/mosa/import/
   scp deploy\laptop\snapshots\mosa_golden_photos.zip root@IP_VPS:/opt/mosa/import/
   ```

   Nếu Windows báo không đọc được thư mục Backup, sao chép file `.bak` ra Desktop bằng quyền Administrator rồi `scp` từ đó.

3. Trên VPS:

   ```bash
   cd /opt/mosa/deploy/vps
   bash scripts/restore-data.sh /opt/mosa/import/mosa_golden.bak /opt/mosa/import/mosa_golden_photos.zip
   ```

   Script hỏi xác nhận (gõ `YES`), nạp CSDL, nối lại tài khoản `mosa_app` (khôi phục từ laptop để lại tài khoản "mồ côi" nên script chạy `ALTER USER ... WITH LOGIN`), chạy lại `setup` để cấp quyền và Row-Level Security, chép ảnh, rồi bật lại API và web.

4. Nếu bản sao trên laptop đã lưu thông tin cổng thanh toán đã mã hóa, hãy chép giá trị `Security__SecretsKey` hoặc `SECRETS_KEY` từ `demo.env` của laptop vào `SECRETS_KEY` trong `.env` của VPS **trước** khi restore, rồi `docker compose --env-file .env up -d api`. Nếu chỉ dùng COD thì không cần.

5. Mật khẩu quản trị nền tảng sau khi restore là mật khẩu **đã có trong dữ liệu laptop**, không phải mật khẩu vừa nhập ở `make-env.sh` (script chỉ tạo quản trị viên khi chưa tồn tại). Đăng nhập bằng tài khoản cũ rồi đổi mật khẩu ngay.

## Bước 7. Kiểm tra sau khi lên mạng

Bạn tự kiểm tra bằng điện thoại (tắt Wi-Fi, dùng 4G để chắc là truy cập từ internet):

- `https://mosa-shop.id.vn` có ổ khóa, trang chủ có danh mục và banner.
- Mở một cửa hàng, xem ảnh sản phẩm, thêm vào giỏ, đặt hàng COD.
- Đăng nhập chủ cửa hàng tại `/business/login`, quản trị nền tảng tại `/platform/login`.
- Mở chat trợ lý: hỏi một câu để biết khóa Gemini chạy; thử chuyển sang tab Nhân viên.
- Đăng ký tài khoản mới: nếu đã cấu hình email, thư xác nhận tới hộp thư; nếu chưa, xem link trong log bằng `docker compose --env-file .env logs api --tail 100`.

Gửi cho mình tên miền thật khi đã lên; mình có thể kiểm tra từ bên ngoài (HTTPS, tiêu đề bảo mật, các đường dẫn chính) và ghi kết quả vào báo cáo kiểm thử.

### Danh sách bảo mật trước khi mở cho người khác xem

- Đổi mật khẩu quản trị nền tảng; vô hiệu hóa các tài khoản demo không còn dùng (ví dụ `demo.staff`), và các cửa hàng thử nghiệm (`demo-shop`, `new-shop`, `ui-shop`, `other-shop`, `kyb-shop`, `claude-test-shop`) nếu không muốn người xem thấy chúng.
- Tài khoản mua hàng thử (ví dụ Boy Shopper) có mật khẩu cũ từ laptop: đổi hoặc xóa nếu mật khẩu đó bạn dùng ở nơi khác.
- Không gửi file `.env` cho ai. Không đưa lên GitHub.
- Đổi mật khẩu root của VPS (lệnh `passwd`) và, nếu quen, chuyển sang đăng nhập bằng khóa SSH.

## Vận hành hằng ngày

| Việc | Lệnh (trên VPS, trong `/opt/mosa/deploy/vps`) |
|------|-----------------------------------------------|
| Xem trạng thái, ổ đĩa, bộ nhớ, log API | `bash scripts/status.sh` |
| Xem log chi tiết | `docker compose --env-file .env logs -f api` (hoặc `web`, `caddy`, `sqlserver`) |
| Sao lưu ngay (CSDL + ảnh) | `bash scripts/backup.sh` (lưu vào `backups/`, giữ 14 ngày) |
| Chạy file SQL nâng cấp (ví dụ `upgrade-assistant-name.sql`) | `bash scripts/run-sql.sh ../../docs/upgrade-assistant-name.sql` |
| Khởi động lại | `docker compose --env-file .env restart api web` |

**Sao lưu tự động mỗi ngày lúc 3 giờ sáng:** chạy `crontab -e`, thêm dòng

```
0 3 * * * cd /opt/mosa/deploy/vps && bash scripts/backup.sh >> backups/backup.log 2>&1
```

Bản sao lưu nằm cùng ổ đĩa với dữ liệu nên chưa phải bản an toàn thật: thỉnh thoảng tải thư mục `backups` về laptop (`scp -r root@IP_VPS:/opt/mosa/deploy/vps/backups .`).

**Cập nhật phiên bản mới:** trên laptop chạy lại `pack.ps1`, `scp mosa-deploy.zip` lên `/opt/mosa/`, rồi trên VPS:

```bash
cd /opt/mosa && unzip -oq mosa-deploy.zip && sed -i 's/\r$//' deploy/vps/scripts/*.sh
cd deploy/vps && bash scripts/update.sh
```

`update.sh` sao lưu trước, build lại, chạy `setup` (áp dụng thêm quy tắc RLS mới) và kiểm tra lại. Dữ liệu và ảnh nằm trong volume nên không mất. Nếu bản mới có file `docs/upgrade-*.sql`, chạy nó bằng `run-sql.sh` trước `update.sh`.

**Khôi phục từ bản sao lưu:** `bash scripts/restore-data.sh backups/mosa_YYYYMMDD-HHMM.bak backups/photos_YYYYMMDD-HHMM.tgz`.

## Xử lý sự cố thường gặp

| Hiện tượng | Nguyên nhân thường gặp | Cách xử lý |
|------------|------------------------|-----------|
| `deploy.sh` báo "does not answer yet" | DNS chưa trỏ đúng, hoặc cổng 80/443 bị chặn ở tường lửa của nhà cung cấp | `nslookup`, mở cổng, rồi `docker compose --env-file .env logs caddy --tail 50` |
| Trình duyệt báo chứng chỉ không hợp lệ | Let's Encrypt chưa cấp xong, hoặc DNS đang sai | Chờ 1–2 phút; xem log caddy; kiểm tra lại DNS |
| Trang chạy nhưng đăng nhập báo lỗi mạng | `NEXT_PUBLIC_API_URL` bị đổi khi build | Giữ `/api` trong `docker-compose.yml`, build lại bằng `update.sh` |
| `no space left on device` | Ổ đĩa đầy do image cũ, log | `docker image prune -af`, xem `df -h`, xóa bớt `backups/` cũ |
| Build bị `Killed` | Thiếu RAM | Kiểm tra `free -m`; cần ≥4 GB hoặc swap (bootstrap đã tạo 2 GB) |
| API báo lỗi đăng nhập CSDL sau khi restore | Tài khoản `mosa_app` mồ côi | `restore-data.sh` đã xử lý; nếu restore bằng tay, chạy lại script hoặc `ALTER USER [mosa_app] WITH LOGIN = [mosa_app]` |
| Không nhận được email xác nhận | Chưa cấu hình `MAIL_*` hoặc sai mật khẩu ứng dụng | Sửa `.env`, `docker compose --env-file .env up -d api` |
| Chat AI trả lời "trợ lý đang bận" | Thiếu hoặc sai `AI_API_KEY`, hết hạn mức | Kiểm tra khóa; xem `logs api` |

Sửa `.env` xong luôn chạy `docker compose --env-file .env up -d` để áp dụng (riêng thay đổi `DOMAIN` cần build lại web: `bash scripts/update.sh`).

## Chi phí ước tính

- Tên miền: lệ phí đăng ký cộng phí duy trì hằng năm của nhà đăng ký bạn chọn.
- VPS 4 GB RAM: khoảng 200.000–380.000 đồng mỗi tháng (giá tham khảo, cần xem lại).
- HTTPS (Let's Encrypt), Docker, SQL Server Express, Caddy: miễn phí.
- Khóa Gemini: theo hạn mức miễn phí hoặc trả phí của Google AI Studio.

## Ghi vào báo cáo (gợi ý)

- Kiến trúc triển khai: sơ đồ Caddy → API/Web → SQL Server trên một VPS; lý do chọn một tên miền với cửa hàng theo đường dẫn.
- Bảo mật khi triển khai: HTTPS tự động, tường lửa chỉ mở 22/80/443, cơ sở dữ liệu không mở cổng, tài khoản chạy ứng dụng quyền tối thiểu cộng RLS, bí mật tách khỏi mã nguồn, sao lưu định kỳ.
- Quy trình cập nhật và khôi phục (`update.sh`, `backup.sh`, `restore-data.sh`).
