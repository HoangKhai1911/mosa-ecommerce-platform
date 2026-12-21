# MOSA – nền tảng thương mại điện tử đa cửa hàng với trợ lý AI mua sắm an toàn

MOSA là nền tảng SaaS đa cửa hàng (multi-tenant) cho các shop bán hàng trực tuyến nhỏ ở Việt Nam. Nhiều cửa hàng dùng chung một ứng dụng và một cơ sở dữ liệu, nhưng mỗi cửa hàng chỉ thấy dữ liệu của chính mình. Mỗi cửa hàng còn có một trợ lý AI ("MOSA AI") trả lời khách dựa trên danh mục sản phẩm thật của cửa hàng và có thể đặt đơn thanh toán khi nhận hàng (COD) qua chat, theo các quy tắc do máy chủ cưỡng chế.

Đây là mã nguồn luận văn tốt nghiệp của **Đỗ Nguyên Hoàng Khai (B2205990)**, Trường Đại học Cần Thơ, giảng viên hướng dẫn **TS. Thái Minh Tuấn** (Dr. Thai Minh Tuan).

English version of this guide: [README.md](README.md)

## Thành phần của dự án

| Phần | Công nghệ | Vị trí |
| --- | --- | --- |
| Back end | C#, .NET 8, ASP.NET Core, Entity Framework Core 8 | `backend/src/Ecom.Api` (API), `Ecom.Domain`, `Ecom.Infrastructure`; test ở `backend/tests/Ecom.Tests` |
| Cơ sở dữ liệu | SQL Server 2022 hoặc Express | dùng chung schema; cách ly dữ liệu bằng Row-Level Security; nhật ký kiểm toán chỉ được thêm, không sửa/xóa |
| Ứng dụng web | Next.js 14, React 18, TypeScript | `frontend/` – trang bán hàng, trang quản trị cửa hàng, trang quản trị nền tảng |
| Trợ lý AI | Gemini hoặc Claude qua bộ chuyển đổi `ILlmClient` | 21 công cụ (6 công cụ cho khách chưa đăng nhập); mô hình đọc dữ liệu qua công cụ, không được huấn luyện trên dữ liệu cửa hàng |
| Triển khai | Script PowerShell cho một laptop Windows; Docker Compose + Caddy cho máy chủ | `deploy/laptop/`, `deploy/vps/`, `deploy/docker-compose.prod.yml` |

```
backend/        API ASP.NET Core, solution Ecom.sln, unit và integration test, mẫu yêu cầu .http
frontend/       Ứng dụng web Next.js
deploy/laptop/  Script PowerShell chạy toàn bộ demo trên một laptop Windows (không cần Docker)
deploy/vps/     Một VPS với tên miền riêng: Docker Compose, Caddy (HTTPS tự động), các script hỗ trợ
deploy/         docker-compose.prod.yml, Caddyfile và .env.production.example (máy chủ web và API tách riêng)
docs/           Kiến trúc, API, ERD, use case, bảo mật, hướng dẫn triển khai, kịch bản demo, script SQL nâng cấp
scripts/        smoke.sh (kiểm tra sau khi triển khai) và backup.sql
tools/seed/     Script tùy chọn tạo sản phẩm mẫu cho các cửa hàng demo
docker-compose.yml   Chỉ để phát triển: SQL Server và API trong container với khóa mẫu
.github/        Quy trình tích hợp liên tục (build, tạo cơ sở dữ liệu, chạy toàn bộ test)
```

## 1. Yêu cầu cài đặt

| Công cụ | Phiên bản | Dùng để |
| --- | --- | --- |
| Git | bản mới | lấy mã nguồn |
| .NET SDK | 8.x | back end và test |
| Node.js và npm | Node 20 | ứng dụng web |
| SQL Server | 2022 hoặc Express, **bật xác thực hỗn hợp (SQL và Windows)** | cơ sở dữ liệu; API chạy bằng một SQL login ít quyền |
| Windows PowerShell | 5.1 trở lên | chỉ cho các script một-laptop trong `deploy/laptop/` |
| Docker và Compose | bản mới | chỉ cho triển khai lên máy chủ |
| API key của Google AI Studio (Gemini) hoặc Anthropic | tùy chọn | trợ lý AI; không có key thì trợ lý trả lời bằng thông báo dự phòng và chuyển cuộc chat cho nhân viên |
| Tài khoản SMTP hoặc smtp4dev | tùy chọn | e-mail (link đăng ký, đặt lại mật khẩu); không có thì API chỉ ghi nội dung thư vào log |

## 2. Chạy nhanh trên một laptop Windows (cách nên dùng để thử hệ thống)

Cách này không cần Docker. Các script build API và ứng dụng web, thiết lập cơ sở dữ liệu và khởi động mọi thứ.

### 2.1 Lấy mã nguồn

```powershell
git clone https://github.com/hoangkhai1911/mosa-ecommerce-platform.git
cd mosa-ecommerce-platform
```

### 2.2 Chuẩn bị SQL Server

1. Bật **SQL Server and Windows Authentication mode** (SQL Server Management Studio: chuột phải server > Properties > Security) rồi khởi động lại dịch vụ SQL Server. API dùng một SQL login do quy trình setup tạo ra.
2. Chọn tên cơ sở dữ liệu, ví dụ `EcomDev`. Setup tự tạo cơ sở dữ liệu nếu chưa có. Nếu tự tạo thì nó phải trống: quy trình setup từ chối chạy trên cơ sở dữ liệu đã có bảng của ứng dụng khác.

   ```powershell
   sqlcmd -S .\SQLEXPRESS -E -Q "CREATE DATABASE EcomDev"     # tùy chọn
   ```

### 2.3 Tạo tệp cấu hình

```powershell
Copy-Item deploy\laptop\demo.env.example deploy\laptop\demo.env
notepad deploy\laptop\demo.env
```

`demo.env` đã bị git bỏ qua; tuyệt đối không commit. Mỗi dòng một cặp `KEY=VALUE`, không đặt trong dấu nháy:

| Khóa | Giá trị |
| --- | --- |
| `DB_SERVER` | instance của bạn, ví dụ `.\SQLEXPRESS` |
| `DB_NAME` | tên cơ sở dữ liệu, ví dụ `EcomDev` |
| `APP_DB_USER`, `APP_DB_PASSWORD` | tên login **mới** (ví dụ `mosa_app`) và một mật khẩu tùy ý. Tránh dấu `;` và `=` trong mật khẩu. Setup tạo login nếu chưa có nhưng không bao giờ đổi mật khẩu của login đã tồn tại |
| `JWT_SECRET` | ít nhất 32 ký tự (lệnh tạo bên dưới) |
| `SECRETS_KEY` | Base64 của 32 byte ngẫu nhiên (lệnh tạo bên dưới) |
| `ADMIN_EMAIL`, `ADMIN_PASSWORD` | tài khoản quản trị nền tảng do setup tạo (quản trị đã có thì được giữ nguyên). Dùng ít nhất 12 ký tự |
| `AI_PROVIDER`, `AI_API_KEY`, `GEMINI_MODEL`, `GEMINI_FALLBACK_MODEL` | tùy chọn; key lấy từ Google AI Studio |
| `MAIL_HOST`, `MAIL_PORT`, `MAIL_SSL`, `MAIL_FROM`, `MAIL_USER`, `MAIL_PASSWORD` | tùy chọn; xem mục 2.6 |

Tạo hai giá trị bí mật:

```powershell
$b = New-Object byte[] 48; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); [Convert]::ToBase64String($b)   # JWT_SECRET
$b = New-Object byte[] 32; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); [Convert]::ToBase64String($b)   # SECRETS_KEY
```

Hãy giữ một bản sao của `SECRETS_KEY`: khóa này mã hóa thông tin cổng thanh toán mà cửa hàng lưu, mất khóa thì không đọc lại được. Đổi `JWT_SECRET` chỉ khiến mọi người bị đăng xuất.

### 2.4 Build, thiết lập và khởi động

```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass
.\deploy\laptop\start-demo.ps1 -Build -Setup
```

Lần đầu mất vài phút: script publish API, chạy `npm ci` và `npm run build` cho ứng dụng web, tạo schema, áp dụng Row-Level Security, tạo login ứng dụng và thêm dữ liệu tham chiếu. Hai cửa sổ (API và web) sẽ mở và giữ nguyên; đừng đóng khi đang dùng. Khi mọi thứ phản hồi, script in `MOSA is running.` và mở http://localhost:3000.

Những lần sau chỉ cần `.\deploy\laptop\start-demo.ps1` và dừng bằng `.\deploy\laptop\stop-demo.ps1`. Chỉ dùng lại `-Build` khi bạn đổi mã nguồn, và `-Setup` khi đổi script cơ sở dữ liệu (chạy lại an toàn).

Cổng: web 3000 và API 3001, cả hai chỉ trên máy này. Trình duyệt chỉ nói chuyện với cổng 3000; máy chủ web chuyển `/proxy-api/*` sang API. Thêm `-Lan` để điện thoại cùng Wi-Fi truy cập cổng web.

### 2.5 Các bước đầu tiên trong ứng dụng

| Ai | Địa chỉ | Ghi chú |
| --- | --- | --- |
| Quản trị nền tảng | http://localhost:3000/platform/login | đăng nhập bằng `ADMIN_EMAIL` và `ADMIN_PASSWORD` trong `demo.env`; xem danh sách cửa hàng, duyệt tài liệu, đổi trạng thái cửa hàng |
| Chủ cửa hàng | http://localhost:3000/business/register (cửa hàng mới), http://localhost:3000/business/login | link đăng ký gửi qua e-mail (xem mục 2.6); sau đó làm việc ở trang quản trị `/dashboard` |
| Nhân viên cửa hàng | http://localhost:3000/login?tab=staff | tài khoản do chủ cửa hàng tạo ở mục Nhân viên; mật khẩu tạm chỉ hiện một lần |
| Khách mua hàng | `/s/<slug-cửa-hàng>` | đăng ký hoặc đăng nhập theo từng cửa hàng; khung chat trợ lý nằm trên trang bán hàng |

Gợi ý chạy thử: đăng ký một cửa hàng, thêm vài sản phẩm và tồn kho, mở trang bán hàng, hỏi trợ lý về một sản phẩm và để nó đặt đơn COD (nó hiển thị bản tóm tắt do máy chủ viết và chỉ đặt đơn sau khi bạn xác nhận ở tin nhắn kế tiếp), rồi trả lời cuộc chat được chuyển giao với vai trò nhân viên. Kịch bản demo đầy đủ ở [docs/DEMO.md](docs/DEMO.md). Để tạo sản phẩm mẫu cho nhiều cửa hàng demo, xem `tools/seed/HUONG-DAN-SEED.md`.

### 2.6 Đọc e-mail khi chưa có tài khoản thư thật

Khi `MAIL_HOST` để trống, API chỉ ghi e-mail vào log (cửa sổ API). Để có hộp thư đúng nghĩa, cài smtp4dev và đặt bốn giá trị trong `demo.env`:

```powershell
dotnet tool install -g Rnwood.Smtp4dev
smtp4dev --smtpport=2525        # hộp thư tại http://localhost:5000
```

```
MAIL_HOST=localhost
MAIL_PORT=2525
MAIL_SSL=false
MAIL_FROM=shop@mosa.local
```

Với thư thật (ví dụ Gmail bật xác minh 2 bước và dùng App password) đặt `MAIL_HOST=smtp.gmail.com`, `MAIL_PORT=587`, `MAIL_SSL=true`, cùng `MAIL_USER` / `MAIL_PASSWORD`. Khởi động lại demo sau khi đổi `demo.env`.

### 2.7 Các script khác trong `deploy/laptop/`

| Script | Công dụng |
| --- | --- |
| `start-demo.ps1`, `stop-demo.ps1` | khởi động và dừng API cùng máy chủ web |
| `start-public.ps1`, `stop-public.ps1`, `restart-public.ps1` | tùy chọn: đặt Caddy và đường hầm Cloudflare phía trước để trình diễn demo trên một địa chỉ https công khai tạm thời (cần cài `caddy` và `cloudflared`; chỉ dùng dữ liệu demo; xem [docs/HUONG-DAN-CHAY-CONG-KHAI.md](docs/HUONG-DAN-CHAY-CONG-KHAI.md)) |
| `test-ai.ps1` | kiểm tra trực tiếp AI key và các mô hình, in trạng thái và thời gian của từng mô hình |
| `sync-local-config.ps1` | sao chép cấu hình mail và AI từ user-secrets của bạn vào `demo.env` |
| `snapshot.ps1` | lưu hoặc khôi phục bản sao của cơ sở dữ liệu và ảnh sản phẩm (`-Save`, `-Restore`) |

Chi tiết hơn: [docs/DEPLOY-LAPTOP.md](docs/DEPLOY-LAPTOP.md).

## 3. Cài đặt cho lập trình viên (mọi hệ điều hành)

### 3.1 Cơ sở dữ liệu

1. Trong `backend/src/Ecom.Api/appsettings.Development.json`, đặt `ConnectionStrings:DefaultConnection` trỏ tới **instance SQL Server của bạn** và một tên cơ sở dữ liệu (tệp gửi kèm tên máy của tác giả; hãy thay). Để theo nguyên tắc ít quyền, đặt thêm `ConnectionStrings:App` là một SQL login: quy trình setup tạo login đó và chỉ cấp đúng các quyền API cần. Nếu login ứng dụng là login Windows có quyền quản trị hệ thống thì Row-Level Security vẫn lọc dòng nhưng việc cấm sửa/xóa nhật ký kiểm toán bị bỏ qua, nên chỉ dùng cho phát triển.
2. Dùng một tên cơ sở dữ liệu mới, trống. Chạy:

```bash
cd backend
dotnet restore && dotnet build
dotnet run --project src/Ecom.Api -- setup    # cơ sở dữ liệu, schema, Row-Level Security, dữ liệu mẫu; chạy lại an toàn
```

Tệp development cũng chứa một quản trị viên mẫu ở mục `Seed` và một khóa ký mẫu. Hãy đổi chúng trước khi cho người khác xem hệ thống.

### 3.2 Back end

```bash
cd backend
dotnet run --project src/Ecom.Api             # API tại http://localhost:3001
```

Mở http://localhost:3001/api/health. API khỏe sẽ trả mã 200 sau khi kiểm tra cơ sở dữ liệu. Các mẫu yêu cầu HTTP cho từng nhóm chức năng nằm trong `backend/http/`.

### 3.3 Ứng dụng web

```bash
cd frontend
cp .env.example .env.local      # Windows: copy; chứa NEXT_PUBLIC_API_URL=http://localhost:3001/api
npm install
npm run dev                     # http://localhost:3000
```

Khởi động API trước. API phải cho phép http://localhost:3000 trong `Cors:Origins`; cấu hình development đã có sẵn. `npm run typecheck` kiểm tra TypeScript.

### 3.4 AI key và e-mail khi phát triển

Dùng user-secrets (chỉ được đọc khi `ASPNETCORE_ENVIRONMENT=Development`) để không đưa bí mật vào repository:

```bash
cd backend/src/Ecom.Api
dotnet user-secrets set "Ai:ApiKey" "<key của bạn>"
dotnet user-secrets set "Mail:Host" "localhost"
```

### 3.5 Chạy test

```bash
cd backend
dotnet test                                   # chỉ unit test
export ECOM_TEST_APP_CS="<chuỗi kết nối cơ sở dữ liệu test>"   # PowerShell: $env:ECOM_TEST_APP_CS = "..."
dotnet test                                   # lúc này chạy cả integration test
```

Integration test bị bỏ qua cho đến khi đặt biến môi trường. Các test về việc cấm sửa nhật ký kiểm toán chỉ chạy khi chuỗi kết nối dùng SQL login. Hãy dùng một cơ sở dữ liệu test trống đã qua `setup`. Mô hình ngôn ngữ được thay bằng bản giả trong mọi test nên không cần AI key. Các bước tương tự chạy trong `.github/workflows/ci.yml` ở mỗi lần push.

### 3.6 Stack phát triển trong Docker (tùy chọn)

`docker compose --profile full up --build` khởi động SQL Server và API với khóa mẫu (chỉ để phát triển; ứng dụng web khởi động như ở 3.3).

## 4. Triển khai lên máy chủ

### Cách A – một VPS với tên miền riêng (Docker Compose, HTTPS tự động)

Tệp nằm ở `deploy/vps/`. Hướng dẫn từng bước (tiếng Việt) là [docs/HUONG-DAN-TRIEN-KHAI.md](docs/HUONG-DAN-TRIEN-KHAI.md). Tóm tắt:

1. Mua tên miền, thuê VPS Ubuntu 22.04 hoặc 24.04 và trỏ DNS của tên miền về địa chỉ IP của VPS.
2. Trên máy của bạn chạy `deploy\vps\scripts\pack.ps1` để tạo `mosa-deploy.zip` (bỏ qua `node_modules`, bản build, ảnh, `demo.env` và mật khẩu) rồi tải lên máy chủ, ví dụ vào `/opt/mosa`.
3. Trên máy chủ, chạy một lần: `sudo bash deploy/vps/scripts/bootstrap-server.sh` (Docker, tường lửa, tự động cập nhật bảo mật).
4. Tạo cấu hình (script tự sinh mọi khóa bí mật): `cd /opt/mosa/deploy/vps && bash scripts/make-env.sh`
5. Build và khởi động: `bash scripts/deploy.sh`. Cập nhật về sau bằng `bash scripts/update.sh` (tự sao lưu trước); sao lưu bằng `scripts/backup.sh`.

`deploy/vps/.env` chứa bí mật và không bao giờ được commit. Hãy sao lưu `SECRETS_KEY` riêng.

### Cách B – máy chủ web và API tách riêng, SQL Server bên ngoài

Tệp: `deploy/docker-compose.prod.yml`, `deploy/Caddyfile`, `deploy/.env.production.example`. Tham khảo: [docs/DEPLOY.md](docs/DEPLOY.md).

```bash
cp deploy/.env.production.example deploy/.env      # điền mọi giá trị; tạo khóa bằng openssl rand -base64 48 / 32
docker compose -f deploy/docker-compose.prod.yml --env-file deploy/.env build
docker compose -f deploy/docker-compose.prod.yml --env-file deploy/.env --profile tools run --rm migrate
docker compose -f deploy/docker-compose.prod.yml --env-file deploy/.env up -d
./scripts/smoke.sh https://api.example.com https://shop.example.com
```

`migrate` chạy lại an toàn (schema, chính sách Row-Level Security, quản trị viên); hãy chạy lại sau mỗi bản phát hành có đổi cơ sở dữ liệu. Smoke script kiểm tra API trả lời ở cả hai endpoint health, endpoint được bảo vệ từ chối cuộc gọi ẩn danh bằng mã 401 và trang đăng nhập tải được.

### Nâng cấp cơ sở dữ liệu đã có

Cơ sở dữ liệu mới không cần script nâng cấp: `setup` / `migrate` tạo schema hiện tại. Với cơ sở dữ liệu tạo bởi phiên bản cũ, chạy các script `docs/upgrade-*.sql` mới hơn cơ sở dữ liệu của bạn, cũ nhất trước (theo số batch trong tên tệp), trong SQL Server Management Studio, rồi chạy lại `setup` / `migrate`.

### Sao lưu

Hằng đêm: `scripts/backup.sql` (sửa tên cơ sở dữ liệu và thư mục sao lưu trước) hoặc `deploy/vps/scripts/backup.sh` trên VPS. Chép bản sao ra khỏi máy chủ và thử khôi phục ít nhất một lần.

## 5. Tài liệu

| Tệp | Nội dung |
| --- | --- |
| [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md), [docs/ERD.md](docs/ERD.md), [docs/ERD-phase2.md](docs/ERD-phase2.md), [docs/USECASE.md](docs/USECASE.md) | ghi chú thiết kế, mô tả thực thể – quan hệ và use case viết trong quá trình phát triển |
| [docs/API.md](docs/API.md) | mọi endpoint |
| [docs/SECURITY.md](docs/SECURITY.md), [docs/BACKLOG.md](docs/BACKLOG.md) | danh sách kiểm tra bảo mật trước khi ra mắt; các thiếu sót đã biết và hạng mục ngoài phạm vi |
| [docs/DEMO.md](docs/DEMO.md) | kịch bản demo theo từng vai trò |
| [docs/DEVELOPMENT-NOTES.md](docs/DEVELOPMENT-NOTES.md) | README gốc thời phát triển (lịch sử các giai đoạn) |

Luận văn là mô tả chính thức của thiết kế cuối cùng; nếu ghi chú phát triển khác luận văn thì theo luận văn.

## 6. Xử lý sự cố

| Triệu chứng | Nguyên nhân và cách xử lý |
| --- | --- |
| `Missing ...demo.env` | Sao chép `demo.env.example` thành `demo.env` và điền (bước 2.3). |
| `The app login cannot sign in to SQL Server` | Đã có login cùng tên với mật khẩu khác: đặt `APP_DB_USER` mới rồi chạy lại với `-Setup`. Hoặc xác thực SQL đang tắt: bật chế độ hỗn hợp và khởi động lại dịch vụ SQL Server. |
| `Database setup failed` | Cơ sở dữ liệu phải trống (hoặc đã được ứng dụng này setup) và SQL Server phải chấp nhận login Windows của bạn làm owner. |
| `Port 3000 (hoặc 3001) is already in use` | Đóng các cửa sổ `dotnet run` / `npm run dev` cũ hoặc chạy `stop-demo.ps1`. |
| `'node' is not recognized` ở cửa sổ web | Mở cửa sổ PowerShell **mới** (cửa sổ mở lâu có thể mang PATH bị hỏng) rồi chạy lại script. |
| `The API did not become healthy` | Lần khởi động đầu có thể mất hơn một phút. Đọc cửa sổ API hoặc `deploy\laptop\out\api.log`, sửa lỗi, chạy `stop-demo.ps1` rồi khởi động lại. |
| Đăng nhập báo `Invalid email or password` | Cùng một thông báo cho sai mật khẩu, e-mail không tồn tại và tài khoản sai loại so với trang (khách mua hàng, nhân viên cửa hàng, chủ cửa hàng và quản trị nền tảng dùng trang hoặc tab đăng nhập riêng). Mật khẩu cần 12–128 ký tự. Link đặt lại mật khẩu chỉ dùng được một lần. |
| Quá nhiều yêu cầu (429) | Giới hạn theo IP mỗi phút: 10 lần đăng nhập, 5 lần đăng ký, 10 yêu cầu đặt lại mật khẩu, 30 tin nhắn chat. Chờ một phút. |
| Trợ lý báo không khả dụng | Chạy `.\deploy\laptop\test-ai.ps1` để xem trạng thái từng mô hình; kiểm tra `AI_API_KEY`. Không có key thì trợ lý trả lời bằng thông báo dự phòng và chuyển cho nhân viên. Mạng chậm có thể cần `AI_TIMEOUT_SECONDS=20`. |
| Không nhận được e-mail | `MAIL_HOST` trống hoặc sai nên thư chỉ xuất hiện trong cửa sổ API và `deploy\laptop\out\api.log`; xem mục 2.6. |

## 7. Lưu ý bảo mật

- Không bao giờ commit `deploy/laptop/demo.env`, `deploy/.env`, `deploy/vps/.env`, `.env.local`, user-secrets, API key hay token đường hầm. `.gitignore` của repository đã loại chúng; hãy chạy `git status` trước mỗi lần commit.
- Ảnh sản phẩm và tài liệu doanh nghiệp tải lên được lưu trong `backend/src/Ecom.Api/Storage/` khi hệ thống chạy và bị git bỏ qua.
- Các khóa mẫu trong `appsettings.Development.json` và `docker-compose.yml` là công khai và chỉ dành cho phát triển. API từ chối khởi động ở chế độ Production nếu còn dùng chúng.
- Các script đường hầm công khai chỉ dùng để trình diễn ngắn với dữ liệu demo.
- Các hạn chế đã biết (token trong local storage, chưa có Content-Security-Policy, bộ đếm giới hạn trong bộ nhớ, chưa có penetration test, cảnh báo bảo mật của Next.js 14) được liệt kê ở mục 6.3 của luận văn và trong `docs/BACKLOG.md`.

## 8. Giấy phép và sử dụng học thuật

Được viết cho luận văn tốt nghiệp tại Trường Đại học Cần Thơ. Vui lòng liên hệ tác giả trước khi dùng lại mã nguồn ngoài mục đích học tập và đánh giá.
