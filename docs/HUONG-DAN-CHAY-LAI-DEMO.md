# Hướng dẫn chạy lại demo MOSA E-Commerce Platform

Ngày 23/12/2026 · Sinh viên Đỗ Nguyên Hoàng Khai (B2205990)

Bản mới nhất của tài liệu này nằm trên GitHub: https://github.com/hoangkhai1911/mosa-ecommerce-platform/blob/main/docs/HUONG-DAN-CHAY-LAI-DEMO.md. Bản `.docx` và `.pdf` nộp kèm luận văn có cùng nội dung.

Tài liệu viết cho người chỉ có địa chỉ GitHub của dự án. Từ một máy Windows chưa cài gì, làm theo từng mục là dựng lại được toàn bộ hệ thống. Mỗi bước có lệnh để chạy, kết quả đúng để đối chiếu và cách xử lý khi gặp lỗi.

## Mục lục

- [Bắt đầu từ đâu](#bắt-đầu-từ-đâu)
- [Khởi động nhanh](#khởi-động-nhanh)
- [1. Tổng quan](#1-tổng-quan)
- [2. Yêu cầu hệ thống và cài đặt công cụ](#2-yêu-cầu-hệ-thống-và-cài-đặt-công-cụ)
- [3. Lấy mã nguồn](#3-lấy-mã-nguồn)
- [4. Cấu hình](#4-cấu-hình)
- [5. Tạo cơ sở dữ liệu, bật Row-Level Security và khởi động](#5-tạo-cơ-sở-dữ-liệu-bật-row-level-security-và-khởi-động)
- [6. Chạy back end (API) và kiểm tra](#6-chạy-back-end-api-và-kiểm-tra)
- [7. Chạy giao diện web và kiểm tra](#7-chạy-giao-diện-web-và-kiểm-tra)
- [8. Tài khoản và các bước chạy thử theo từng vai trò](#8-tài-khoản-và-các-bước-chạy-thử-theo-từng-vai-trò)
- [9. Trợ lý ảo MOSA AI](#9-trợ-lý-ảo-mosa-ai)
- [10. Chạy kiểm thử tự động](#10-chạy-kiểm-thử-tự-động)
- [11. Xử lý sự cố](#11-xử-lý-sự-cố)
- [Phụ lục A. Cổng, địa chỉ và thư mục](#phụ-lục-a-cổng-địa-chỉ-và-thư-mục)
- [Phụ lục B. Các lệnh hay dùng](#phụ-lục-b-các-lệnh-hay-dùng)

## Bắt đầu từ đâu

| Tình huống | Làm gì |
| --- | --- |
| Máy Windows 10 hoặc 11, chưa cài công cụ nào | đọc mục 2 để cài công cụ, rồi làm tiếp mục 3, 4 và 5 |
| Máy Windows đã có Git, .NET SDK 8, Node.js 22 và SQL Server | làm phần "Khởi động nhanh" ngay bên dưới |
| Máy macOS, Linux, hoặc không muốn cài SQL Server lên máy | dùng Cách B (Docker), mục 5.4 |
| Chỉ muốn chạy bộ kiểm thử tự động | mục 10 |
| Đang gặp lỗi | mục 11 |

## Khởi động nhanh

Dành cho Cách A (laptop Windows 10 hoặc 11). Mở **Windows PowerShell** thông thường. Chỉ bước 2 cần mở PowerShell bằng quyền Administrator. Ở bước 1, nếu Windows hiện hộp thoại xin quyền thì chọn Yes. Mỗi bước có mục chi tiết, kèm kết quả đúng và cách xử lý lỗi.

**Bước 1. Cài công cụ** (bỏ qua công cụ đã có; chi tiết ở mục 2):

```powershell
winget install --id Git.Git -e
winget install --id Microsoft.DotNet.SDK.8 -e
winget install --id OpenJS.NodeJS.22 -e
winget install --id Microsoft.SQLServer.2022.Express -e
winget install --id Rnwood.Smtp4dev -e
```

Cài xong, đóng PowerShell và mở cửa sổ mới. Nếu lệnh cài SQL Server báo lỗi, cài bằng bộ cài chính thức (mục 2.4, bước 0).

**Bước 2. Bật đăng nhập bằng SQL của SQL Server** (mở PowerShell bằng quyền Administrator; chi tiết ở mục 2.4). Nếu instance của bạn không phải `.\SQLEXPRESS`, đổi tên cho đúng. Nếu báo không tìm thấy `sqlcmd`, xem mục 2.4 (bước 3):

```powershell
sqlcmd -S .\SQLEXPRESS -E -C -Q "EXEC xp_instance_regwrite N'HKEY_LOCAL_MACHINE', N'Software\Microsoft\MSSQLServer\MSSQLServer', N'LoginMode', REG_DWORD, 2;"
Restart-Service 'MSSQL$SQLEXPRESS' -Force
```

**Bước 3. Lấy mã nguồn** (mục 3):

```powershell
mkdir C:\mosa
cd C:\mosa
git clone https://github.com/hoangkhai1911/mosa-ecommerce-platform.git
cd mosa-ecommerce-platform
```

**Bước 4. Tạo tệp cấu hình** (mục 4). Sao chép tệp mẫu rồi mở bằng Notepad:

```powershell
Copy-Item deploy\laptop\demo.env.example deploy\laptop\demo.env
notepad deploy\laptop\demo.env
```

Sửa các khóa sau, giữ nguyên các khóa còn lại:

| Khóa | Điền gì |
| --- | --- |
| `APP_DB_PASSWORD` | mật khẩu tự đặt cho SQL login của API, không dùng dấu `;` và `=` |
| `JWT_SECRET` | chuỗi ngẫu nhiên do lệnh thứ nhất bên dưới tạo ra |
| `SECRETS_KEY` | chuỗi ngẫu nhiên do lệnh thứ hai bên dưới tạo ra |
| `ADMIN_EMAIL` | e-mail đăng nhập của quản trị nền tảng: giữ `admin@example.com` hoặc đổi sang e-mail của bạn |
| `ADMIN_PASSWORD` | mật khẩu quản trị, từ 12 ký tự |
| `MAIL_HOST` | `localhost` (để nhận thư đăng ký cửa hàng qua smtp4dev) |

```powershell
$b = New-Object byte[] 48; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); [Convert]::ToBase64String($b)
$b = New-Object byte[] 32; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); [Convert]::ToBase64String($b)
```

**Bước 5. Bật hộp thư thử nghiệm** trong một cửa sổ PowerShell riêng và để cửa sổ đó mở (mục 4.4). Nếu không tìm thấy lệnh `smtp4dev`, thử `Rnwood.Smtp4dev --smtpport=2525`:

```powershell
smtp4dev --smtpport=2525
```

**Bước 6. Build, tạo cơ sở dữ liệu và chạy** (mục 5), trong cửa sổ đang đứng ở thư mục `mosa-ecommerce-platform`:

```powershell
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass
.\deploy\laptop\start-demo.ps1 -Build -Setup
```

Lần đầu mất khoảng 10 đến 20 phút. Khi script in `MOSA is running.`, trình duyệt tự mở http://localhost:3000.

**Bước 7. Kiểm tra** (mục 6, 7 và 8). Lệnh `Invoke-RestMethod http://127.0.0.1:3001/api/health` phải in `status` bằng `ok`. Đăng nhập quản trị nền tảng tại http://localhost:3000/platform/login bằng `ADMIN_EMAIL` và `ADMIN_PASSWORD`. Danh sách kiểm tra 10 phút nằm ở mục 8.9.

## 1. Tổng quan

MOSA là nền tảng thương mại điện tử nhiều cửa hàng (multi-tenant) cho các cửa hàng nhỏ tại Việt Nam. Mỗi cửa hàng có trang bán hàng riêng, trang quản trị riêng và trợ lý mua sắm MOSA AI. Các cửa hàng dùng chung một cơ sở dữ liệu, nhưng dữ liệu được cách ly bằng Row-Level Security của SQL Server.

Tài liệu này hướng dẫn dựng lại hệ thống từ mã nguồn cho đến khi chạy được toàn bộ kịch bản demo. Mã nguồn nằm tại https://github.com/hoangkhai1911/mosa-ecommerce-platform (nhánh `main`). Cùng nội dung đó có trong tệp nén `B2205990_DoNguyenHoangKhai_SourceCode.zip` nộp kèm luận văn.

### Hệ thống chạy như thế nào

```
Trình duyệt
   |
   v
Ứng dụng web Next.js (cổng 3000)
   |   mọi yêu cầu /proxy-api/* được chuyển tiếp
   v
API ASP.NET Core (cổng 3001, chỉ nghe trên máy này)
   |-----> SQL Server (cơ sở dữ liệu, Row-Level Security)
   |-----> Gemini hoặc Anthropic (trợ lý AI, cần Internet và khóa API)
   '-----> Máy chủ SMTP hoặc smtp4dev (gửi e-mail)
```

Trình duyệt chỉ làm việc với cổng 3000. Cổng 3001 chỉ dùng nội bộ giữa ứng dụng web và API.

### Chọn cách chạy

|  | Cách A: laptop Windows | Cách B: Docker và Node.js |
| --- | --- | --- |
| Hệ điều hành | Windows 10 hoặc 11 | Windows, macOS, Linux |
| Cơ sở dữ liệu | SQL Server 2022 Express cài trên máy | SQL Server trong container Docker |
| Cách khởi động | một script PowerShell build và chạy cả API lẫn web | Docker chạy API, lệnh `npm run dev` chạy web |
| Chế độ API | Production (gần với môi trường thật) | Development (dành cho phát triển) |
| Thời gian lần đầu | khoảng 10 đến 20 phút sau khi đã cài đủ công cụ | tương tự |
| Khuyến nghị | Cách đã dùng khi bảo vệ luận văn, nên chọn trước | Dùng khi không có máy Windows |

Các mục 2 đến 9 mô tả Cách A. Cách B được tóm tắt ở mục 4.6 và mục 5.4. Mục 10 hướng dẫn chạy kiểm thử tự động và mục 11 liệt kê các lỗi thường gặp kèm cách xử lý. Phụ lục A và B ở cuối tài liệu tóm tắt cổng, thư mục và các lệnh hay dùng.

Thời gian ước tính cho một máy mới (tùy tốc độ mạng và ổ đĩa):

| Giai đoạn | Mục | Thời gian |
| --- | --- | --- |
| Cài công cụ và SQL Server | 2 | 20 đến 40 phút |
| Lấy mã nguồn | 3 | 1 đến 3 phút |
| Cấu hình `demo.env` và smtp4dev | 4 | khoảng 5 phút |
| Build, tạo cơ sở dữ liệu và khởi động lần đầu | 5 | 10 đến 20 phút |
| Chạy thử các kịch bản | 6 đến 9 | 10 đến 20 phút |

### Kết quả khi chạy xong

- Ứng dụng web mở tại http://localhost:3000.
- API trả lời tại http://127.0.0.1:3001/api/health với nội dung `"status":"ok"`.
- Quản trị nền tảng đăng nhập được tại http://localhost:3000/platform/login.
- Chủ cửa hàng đăng ký được cửa hàng mới, khách mua hàng đặt được đơn COD và trợ lý MOSA AI trả lời trong khung chat (khi có khóa API).

## 2. Yêu cầu hệ thống và cài đặt công cụ

### 2.1 Máy tính

- Windows 10 hoặc 11 (64-bit) có PowerShell 5.1 trở lên. Windows đã có sẵn PowerShell.
- RAM từ 8 GB và còn ít nhất 15 GB ổ đĩa trống. SQL Server Express chiếm vài GB, .NET SDK khoảng 1 GB, thư viện `node_modules` cùng bản build giao diện khoảng 2 GB.
- Internet ổn định. Máy tải gói NuGet, gói npm và phông chữ Google Fonts khi build, rồi gọi Gemini khi dùng trợ lý AI.
- Hai cổng 3000 và 3001 còn trống. Script dừng lại nếu một trong hai cổng đang bị chiếm.
- Tài khoản Windows đang dùng có quyền sysadmin trên SQL Server. Tài khoản đã cài SQL Server thường có sẵn quyền này.
- Quyền Administrator trên máy, để cài SQL Server và bật xác thực hỗn hợp.

Kiểm tra nhanh máy của bạn bằng các lệnh sau, không có lệnh nào thay đổi gì trên máy:

```powershell
winver
[math]::Round((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1GB, 1)
[math]::Round((Get-PSDrive C).Free / 1GB, 1)
winget --version
```

- `winver` mở hộp thoại cho biết phiên bản Windows (cần Windows 10 hoặc 11). Đóng hộp thoại sau khi đọc.
- Lệnh thứ hai in dung lượng RAM theo GB, lệnh thứ ba in dung lượng trống của ổ C theo GB. Nếu đặt mã nguồn ở ổ khác, đổi `C` thành tên ổ đó.
- Lệnh cuối in số phiên bản của `winget`, ví dụ `v1.x.xxxxx`. Nếu báo `is not recognized`, cập nhật "App Installer" trong Microsoft Store, hoặc cài công cụ bằng các liên kết tải ở bảng dưới.

### 2.2 Công cụ cần cài

| Công cụ | Phiên bản | Tải về | Ghi chú |
| --- | --- | --- | --- |
| Git | bản mới | https://git-scm.com/download/win | chỉ cần khi lấy mã nguồn bằng lệnh git |
| .NET SDK | 8.0 | https://dotnet.microsoft.com/download/dotnet/8.0 | chọn SDK, không chọn Runtime; script dùng `dotnet publish` |
| Node.js kèm npm | 22 (khuyến nghị) | https://nodejs.org | giao diện đã được build và kiểm tra với Node.js 22. Node.js 20 vẫn chạy được nhưng đã hết hỗ trợ từ 30/04/2026. Các bản 24 và 26 chưa được kiểm tra với dự án |
| SQL Server | 2022 Express, Developer hoặc Standard | https://www.microsoft.com/sql-server/sql-server-downloads | cài ở mục 2.4 (bước 0), rồi bật xác thực hỗn hợp |
| SQL Server Management Studio (SSMS) | tùy chọn | https://learn.microsoft.com/sql/ssms/download-sql-server-management-studio-ssms | xem dữ liệu và bật xác thực hỗn hợp bằng giao diện |
| smtp4dev | bản mới | lệnh `winget install --id Rnwood.Smtp4dev -e` | hộp thư thử nghiệm để nhận link đăng ký cửa hàng (mục 4.4) |
| Khóa API Gemini | tùy chọn | https://aistudio.google.com/apikey | bật trợ lý AI (mục 9) |

**Cài nhanh bằng winget.** Windows 11 và các bản Windows 10 mới có sẵn `winget` (thành phần App Installer). Chạy từng lệnh dưới đây trong PowerShell. Lệnh có thể hỏi đồng ý điều khoản, khi đó gõ `Y` rồi nhấn Enter.

```powershell
winget install --id Git.Git -e
winget install --id Microsoft.DotNet.SDK.8 -e
winget install --id OpenJS.NodeJS.22 -e
winget install --id Rnwood.Smtp4dev -e
```

SQL Server cài riêng ở mục 2.4 (bước 0). Cách B cần thêm Docker: `winget install --id Docker.DockerDesktop -e`. Đừng cài Node.js bằng gói `OpenJS.NodeJS.LTS`: tại thời điểm viết tài liệu (12/2026), gói đó cài Node.js 26, bản chưa được kiểm tra với dự án. Nếu máy không có `winget`, tải từng công cụ từ liên kết ở bảng trên, bấm Next đến hết và giữ nguyên tùy chọn thêm vào PATH.

Sau khi cài xong, đóng mọi cửa sổ PowerShell và mở cửa sổ mới để Windows cập nhật biến PATH. Microsoft đã ngừng hỗ trợ .NET 8 từ ngày 10/11/2026, nhưng bản 8.0 vẫn tải được ở liên kết trên. Mã nguồn nhắm tới .NET 8 nên máy cần đúng bản này. Có thể cài thêm .NET 10 song song mà không xung đột.

### 2.3 Kiểm tra công cụ

```powershell
git --version
dotnet --list-sdks
node --version
npm --version
```

Kết quả đúng:

- `dotnet --list-sdks` có ít nhất một dòng bắt đầu bằng `8.`.
- `node --version` in `v22.` (hoặc `v20.`) kèm số phiên bản phụ.
- Lệnh nào báo `is not recognized` thì đóng rồi mở lại PowerShell. Nếu vẫn lỗi, cài lại công cụ đó và giữ tùy chọn thêm vào PATH.

Ví dụ kết quả của bốn lệnh trên (số phiên bản của bạn có thể khác):

```
git version 2.xx.x.windows.x
8.0.xxx [C:\Program Files\dotnet\sdk]
v22.xx.x
10.x.x
```

Kiểm tra tất cả một lần, gồm cả SQL Server và hai cổng sẽ dùng:

```powershell
foreach ($c in 'git', 'dotnet', 'node', 'npm', 'sqlcmd') {
  if (Get-Command $c -ErrorAction SilentlyContinue) { "{0,-8} OK" -f $c } else { "{0,-8} THIẾU" -f $c }
}
Get-Service | Where-Object { $_.Name -like 'MSSQL*' } | Select-Object Name, Status
foreach ($p in 3000, 3001) {
  if (Get-NetTCPConnection -LocalPort $p -State Listen -ErrorAction SilentlyContinue) { "Cổng $p đang bị chiếm" } else { "Cổng $p còn trống" }
}
```

Mỗi công cụ phải in `OK`. Dịch vụ `MSSQL$SQLEXPRESS` (hoặc `MSSQLSERVER`) phải có `Status` là `Running`. Hai cổng 3000 và 3001 phải còn trống. Công cụ `sqlcmd` chỉ dùng cho các lệnh kiểm tra trong tài liệu, script khởi động không cần đến nó.

### 2.4 Chuẩn bị SQL Server

**Bước 0. Cài SQL Server Express nếu máy chưa có.** Cách A cần một SQL Server chạy ngay trên máy Windows này. Bản miễn phí SQL Server 2022 Express là đủ. Bản Developer hoặc Standard 2022 cũng dùng được, các phiên bản khác chưa được kiểm tra. Bỏ qua bước này nếu lệnh ở bước 1 đã thấy dịch vụ `MSSQL...` đang chạy.

*Cách 1 (nên dùng): bộ cài của Microsoft.*

1. Mở https://www.microsoft.com/download/details.aspx?id=104781 và bấm Download. Tệp tải về tên `SQL2022-SSEI-Expr.exe`.
2. Chạy tệp đó. Windows hỏi quyền Administrator thì chọn Yes. Ở màn hình đầu chọn **Basic**, bấm **Accept** ở điều khoản sử dụng, giữ nguyên thư mục cài đặt rồi bấm **Install**. Bộ cài tải thêm và cài đặt, thời gian tùy tốc độ mạng.
3. Khi xong, màn hình cuối thường cho biết tên instance (mặc định là `SQLEXPRESS`) và chuỗi kết nối. Bấm **Close**. Không cần cài SSMS nếu chỉ làm theo tài liệu này.

*Cách 2: winget.*

```powershell
winget install --id Microsoft.SQLServer.2022.Express -e
```

Lệnh cài im lặng, có thể mất vài phút mà không in gì thêm. Nếu báo lỗi, hoặc sau đó không thấy dịch vụ SQL Server, dùng Cách 1.

Kiểm tra: lệnh `Get-Service 'MSSQL$SQLEXPRESS'` phải cho `Status` là `Running`. Tài khoản Windows đã cài SQL Server thường được cấp quyền sysadmin trên instance mới, bước 4 bên dưới kiểm tra điều này.

**Bước 1. Tìm tên instance.** Giá trị này sẽ điền vào `DB_SERVER` ở mục 4.

```powershell
Get-Service | Where-Object { $_.Name -like 'MSSQL*' } | Select-Object Name, Status
```

Dịch vụ `MSSQL$SQLEXPRESS` cho biết instance là `.\SQLEXPRESS`. Dịch vụ `MSSQLSERVER` cho biết instance mặc định, khi đó dùng `.` làm tên máy chủ.

**Bước 2. Bật xác thực hỗn hợp.** API không chạy bằng tài khoản Windows mà bằng một SQL login ít quyền do bước thiết lập tạo ra, nên SQL Server phải cho phép đăng nhập bằng SQL. Chọn một trong hai cách.

*Cách 1: dùng SSMS.*

1. Mở SSMS và kết nối vào instance bằng Windows Authentication.
2. Bấm chuột phải vào tên máy chủ, chọn Properties, rồi mục Security.
3. Chọn **SQL Server and Windows Authentication mode** và bấm OK.
4. Mở PowerShell bằng quyền Administrator và khởi động lại dịch vụ. Với instance mặc định MSSQLSERVER, đổi tên dịch vụ trong lệnh dưới đây thành MSSQLSERVER:

```powershell
Restart-Service 'MSSQL$SQLEXPRESS'
```

*Cách 2: một lệnh, không cần SSMS.* Mở PowerShell bằng quyền Administrator và chạy hai lệnh dưới đây. Lệnh thứ nhất ghi chế độ đăng nhập vào cấu hình của instance (cách ghi trong tài liệu "Change server authentication mode" của Microsoft), lệnh thứ hai khởi động lại dịch vụ để có hiệu lực. Với instance mặc định `MSSQLSERVER`, đổi `.\SQLEXPRESS` thành `.` và tên dịch vụ thành `MSSQLSERVER`.

```powershell
sqlcmd -S .\SQLEXPRESS -E -C -Q "EXEC xp_instance_regwrite N'HKEY_LOCAL_MACHINE', N'Software\Microsoft\MSSQLServer\MSSQLServer', N'LoginMode', REG_DWORD, 2;"
Restart-Service 'MSSQL$SQLEXPRESS' -Force
```

**Bước 3. Kiểm tra.**

```powershell
sqlcmd -S .\SQLEXPRESS -E -C -Q "SELECT SERVERPROPERTY('IsIntegratedSecurityOnly') AS only_windows"
```

Giá trị `0` nghĩa là xác thực hỗn hợp đã bật. Giá trị `1` nghĩa là chưa bật, hãy làm lại bước 2. Nếu máy chưa có `sqlcmd`, cài bằng `winget install sqlcmd` rồi mở cửa sổ PowerShell mới, hoặc mở New Query trong SSMS và chạy riêng câu `SELECT SERVERPROPERTY('IsIntegratedSecurityOnly')`.

Mọi lệnh `sqlcmd` trong tài liệu đều có `-C`: tùy chọn này cho `sqlcmd` tin cậy chứng chỉ tự ký của SQL Server cài trên máy, thiếu nó thì `sqlcmd` bản mới có thể báo lỗi chứng chỉ. Nếu `sqlcmd` báo không nhận tùy chọn `-C`, bỏ `-C` đi.

**Bước 4. Kiểm tra quyền của tài khoản Windows.** Bước thiết lập cơ sở dữ liệu chạy bằng tài khoản Windows đang đăng nhập, nên tài khoản đó phải là sysadmin của instance.

```powershell
sqlcmd -S .\SQLEXPRESS -E -C -Q "SELECT SUSER_SNAME() AS tai_khoan, IS_SRVROLEMEMBER('sysadmin') AS la_sysadmin"
```

Kết quả đúng: cột `la_sysadmin` bằng `1`. Nếu bằng `0`, nhờ một tài khoản đã là sysadmin chạy lệnh SQL dưới đây (thay `TENMAY\tentaikhoan` bằng giá trị ở cột `tai_khoan`, và bỏ dòng đầu nếu login đã có), rồi chạy lại lệnh kiểm tra:

```sql
CREATE LOGIN [TENMAY\tentaikhoan] FROM WINDOWS;
ALTER SERVER ROLE sysadmin ADD MEMBER [TENMAY\tentaikhoan];
```

Nếu không còn tài khoản nào là sysadmin, làm theo bài "Connect to SQL Server when system administrators are locked out" trên trang tài liệu của Microsoft.

## 3. Lấy mã nguồn

Chọn một trong hai cách: dùng Git (mục 3.1, nên chọn) hoặc tải tệp nén (mục 3.2). Hãy đặt mã nguồn ở thư mục có đường dẫn ngắn, không có dấu cách và không có chữ có dấu, ví dụ `C:\mosa`.

### 3.1 Cách 1: dùng Git

Kho mã nguồn là công khai nên không cần đăng nhập GitHub.

```powershell
mkdir C:\mosa
cd C:\mosa
git clone https://github.com/hoangkhai1911/mosa-ecommerce-platform.git
cd mosa-ecommerce-platform
```

Kết quả đúng: Git in `Cloning into 'mosa-ecommerce-platform'...` rồi kết thúc mà không báo lỗi. Nếu Git hỏi tên đăng nhập hoặc mật khẩu, địa chỉ đã gõ sai (kho là công khai và không cần đăng nhập), hãy kiểm tra lại từng ký tự. Muốn tải nhanh hơn mà không cần lịch sử, thêm `--depth 1` vào lệnh `git clone`. Về sau cập nhật mã nguồn bằng `git pull` (mục 5.6).

### 3.2 Cách 2: dùng tệp nén

**Từ tệp nộp kèm luận văn.** Tệp `B2205990_DoNguyenHoangKhai_SourceCode.zip` chứa đúng mã nguồn trên GitHub, nằm trong một thư mục tên `mosa-ecommerce-platform`. Đặt tệp zip vào thư mục hiện tại của PowerShell rồi chạy:

```powershell
mkdir C:\mosa
Expand-Archive -Path .\B2205990_DoNguyenHoangKhai_SourceCode.zip -DestinationPath C:\mosa
cd C:\mosa\mosa-ecommerce-platform
Get-ChildItem -Recurse -File | Unblock-File
```

Dòng cuối bỏ dấu “tải từ Internet” mà Windows gắn lên các tệp script. Có thể giải nén bằng Explorer (chuột phải, Extract All) thay cho `Expand-Archive`.

**Tải ZIP thẳng từ GitHub (không cần Git và không cần tệp nộp kèm).** Mở https://github.com/hoangkhai1911/mosa-ecommerce-platform, bấm nút xanh **Code**, chọn **Download ZIP**. Hoặc dùng PowerShell:

```powershell
mkdir C:\mosa
cd C:\mosa
Invoke-WebRequest https://github.com/hoangkhai1911/mosa-ecommerce-platform/archive/refs/heads/main.zip -OutFile mosa.zip
Expand-Archive .\mosa.zip -DestinationPath .
cd .\mosa-ecommerce-platform-main
Get-ChildItem -Recurse -File | Unblock-File
```

Thư mục giải nén tên `mosa-ecommerce-platform-main`. Tên này không ảnh hưởng gì vì các script tự tìm thư mục gốc từ vị trí của chính chúng. Bản tải bằng ZIP không phải là kho Git nên không cập nhật được bằng `git pull`. Muốn có bản mới, tải ZIP lại rồi chép tệp `deploy\laptop\demo.env` (và thư mục `backend\src\Ecom.Api\storage` nếu muốn giữ ảnh sản phẩm) sang thư mục mới.

### 3.3 Kiểm tra thư mục

```powershell
dir
```

Kết quả đúng: thấy các thư mục `backend`, `deploy`, `docs`, `frontend`, `tools` và các tệp `README.md`, `README.vi.md`, `docker-compose.yml`. Từ đây mọi lệnh đều chạy trong thư mục `mosa-ecommerce-platform`.

| Thư mục | Nội dung |
| --- | --- |
| `backend` | API ASP.NET Core (`Ecom.sln`) và bộ kiểm thử tự động |
| `frontend` | ứng dụng web Next.js |
| `deploy\laptop` | script chạy cả hệ thống trên một laptop Windows, dùng trong hướng dẫn này |
| `deploy\vps` | cấu hình triển khai lên máy chủ, không dùng ở đây |
| `docs` | tài liệu kiến trúc, bảo mật, API, kịch bản demo và script SQL kiểm tra |
| `tools\seed` | script nạp dữ liệu mẫu cho bốn cửa hàng (tùy chọn, mục 5.5) |
| `scripts` | kiểm tra nhanh API và sao lưu cơ sở dữ liệu |

Dự án không có tập dữ liệu lớn phải tải riêng. Cơ sở dữ liệu được tạo bằng mã nguồn, còn dữ liệu cửa hàng và sản phẩm được tạo trên giao diện hoặc bằng script ở mục 5.5.

## 4. Cấu hình

Mọi cấu hình của Cách A nằm trong một tệp `deploy\laptop\demo.env`. Tệp này chứa mật khẩu và khóa bí mật nên không có trong mã nguồn. Bạn tự tạo nó từ tệp mẫu.

### 4.1 Tạo tệp demo.env

```powershell
Copy-Item deploy\laptop\demo.env.example deploy\laptop\demo.env
notepad deploy\laptop\demo.env
```

Quy tắc viết tệp:

- Mỗi dòng một cặp `KEY=VALUE`, không đặt giá trị trong dấu nháy. Script không bỏ dấu nháy, nên dấu nháy sẽ trở thành một phần của giá trị (ví dụ mật khẩu bị sai).
- Dòng bắt đầu bằng `#` là chú thích.
- Git đã được cấu hình để bỏ qua `demo.env`. Không bao giờ đưa tệp này lên GitHub hay gửi cho người khác.
- Sửa xong, nhấn Ctrl+S trong Notepad rồi đóng. Script chỉ đọc `demo.env` lúc khởi động, nên mọi thay đổi về sau cần khởi động lại demo (`stop-demo.ps1`, rồi `start-demo.ps1`).

### 4.2 Ý nghĩa từng khóa

| Khóa | Điền gì | Bắt buộc |
| --- | --- | --- |
| `DB_SERVER` | instance tìm được ở mục 2.4, ví dụ `.\SQLEXPRESS` | có |
| `DB_NAME` | tên cơ sở dữ liệu, ví dụ `EcomDev`. Script tự tạo nếu chưa có. Nếu bạn tự tạo trước thì cơ sở dữ liệu phải trống | có |
| `APP_DB_USER` | tên SQL login **mới** cho API, ví dụ `mosa_app`. Không dùng tên login đã tồn tại | có |
| `APP_DB_PASSWORD` | mật khẩu tự đặt cho login đó. Không dùng dấu `;` và `=` trong mật khẩu | có |
| `JWT_SECRET` | chuỗi ngẫu nhiên từ 32 ký tự, tạo bằng lệnh ở mục 4.3 | có |
| `SECRETS_KEY` | Base64 của 32 byte ngẫu nhiên, tạo bằng lệnh ở mục 4.3 | có |
| `ADMIN_EMAIL` | e-mail đăng nhập của quản trị nền tảng | có |
| `ADMIN_PASSWORD` | mật khẩu quản trị, dài từ 12 đến 128 ký tự. Không dùng mật khẩu mẫu trong tệp `.example` | có |
| `MAIL_HOST`, `MAIL_PORT`, `MAIL_SSL`, `MAIL_FROM` | máy chủ thư, xem mục 4.4 | cần để đăng ký cửa hàng mới |
| `AI_PROVIDER` | `gemini` (mặc định của script) hoặc `anthropic` | không |
| `AI_API_KEY` | khóa API của nhà cung cấp AI. Để trống thì trợ lý chỉ trả lời bằng thông báo dự phòng | không |
| `GEMINI_MODEL`, `GEMINI_FALLBACK_MODEL` | mô hình chính và mô hình dự phòng, giữ giá trị mặc định | không |
| `AI_TIMEOUT_SECONDS` | số giây chờ mỗi mô hình, tệp mẫu đặt 20 | không |
| `MAIL_USER`, `MAIL_PASSWORD` | chỉ điền khi dùng máy chủ SMTP thật | không |
| `STORAGE_PATH` | thư mục lưu ảnh sản phẩm. Để trống thì dùng `backend\src\Ecom.Api\storage` | không |
| `CF_TUNNEL_TOKEN`, `PUBLIC_URL` | chỉ dùng khi mở demo ra Internet. Bỏ qua trong hướng dẫn này | không |

Khi chạy, script kiểm tra các khóa bắt buộc và dừng ngay với thông báo `demo.env: <KHÓA> is empty.` nếu một khóa để trống, hoặc `demo.env: JWT_SECRET must be at least 32 characters.` nếu `JWT_SECRET` ngắn hơn 32 ký tự. Tệp mẫu đã có sẵn giá trị tạm cho các khóa này để script không dừng, nhưng đó là giá trị công khai trên GitHub: hãy thay `APP_DB_PASSWORD`, `JWT_SECRET`, `SECRETS_KEY` và `ADMIN_PASSWORD` bằng giá trị của riêng bạn.

### 4.3 Tạo hai chuỗi bí mật

Chạy từng lệnh dưới đây. Mỗi lệnh in ra một chuỗi. Dán chuỗi thứ nhất vào `JWT_SECRET` và chuỗi thứ hai vào `SECRETS_KEY`.

```powershell
$b = New-Object byte[] 48; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); [Convert]::ToBase64String($b)
$b = New-Object byte[] 32; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); [Convert]::ToBase64String($b)
```

Hãy giữ một bản sao của `SECRETS_KEY`. Khóa này mã hóa thông tin cổng thanh toán mà cửa hàng lưu, nên mất khóa thì không đọc lại được. Đổi `JWT_SECRET` chỉ khiến mọi người bị đăng xuất.

### 4.4 Cấu hình e-mail với smtp4dev

Chủ cửa hàng chỉ đăng ký được khi mở đường dẫn gửi qua e-mail. Script laptop chạy API ở chế độ Production. Ở chế độ này, nếu `MAIL_HOST` trống thì API không gửi thư và cũng không in đường dẫn ra log, nên không ai đăng ký được cửa hàng mới. Vì vậy cần một máy chủ thư.

smtp4dev là hộp thư thử nghiệm chạy ngay trên máy. Nó nhận thư do API gửi và hiển thị trên một trang web, không gửi thư ra ngoài.

1. Cài smtp4dev, rồi mở một cửa sổ PowerShell mới:

```powershell
winget install --id Rnwood.Smtp4dev -e
```

2. Chạy smtp4dev và để cửa sổ này mở trong suốt thời gian dùng demo:

```powershell
smtp4dev --smtpport=2525
```

Nếu máy báo không tìm thấy lệnh `smtp4dev`, thử `Rnwood.Smtp4dev --smtpport=2525`.

3. Mở http://localhost:5000 để xem hộp thư. Lúc đầu hộp thư trống. Nếu trang không mở được, đọc dòng Now listening on trong cửa sổ smtp4dev để biết đúng địa chỉ.
4. Điền bốn dòng sau vào `demo.env`:

```
MAIL_HOST=localhost
MAIL_PORT=2525
MAIL_SSL=false
MAIL_FROM=shop@mosa.local
```

Để kiểm tra hộp thư (tùy chọn), gửi một thư thử rồi tải lại http://localhost:5000. Thư có tiêu đề `thu thu` phải hiện ra.

```powershell
Send-MailMessage -SmtpServer localhost -Port 2525 -From 'a@mosa.local' -To 'b@mosa.local' -Subject 'thu thu' -Body 'xin chao'
```

Cách cài bằng `dotnet tool install -g Rnwood.Smtp4dev` đòi hỏi .NET 10 SDK, trong khi MOSA chỉ cần .NET 8, nên hướng dẫn này không dùng cách đó. Nếu máy có Docker, chạy `docker run --rm -it -p 5000:80 -p 2525:25 rnwood/smtp4dev` cho kết quả tương tự. Muốn gửi thư thật qua Gmail, bật xác minh 2 bước, tạo App password rồi đặt `MAIL_HOST=smtp.gmail.com`, `MAIL_PORT=587`, `MAIL_SSL=true`, `MAIL_USER` và `MAIL_PASSWORD`.

### 4.5 Ví dụ tệp demo.env đã điền

Thay mọi giá trị trong dấu `<` `>` (kể cả hai dấu đó) bằng giá trị của bạn. Các khóa không nhắc ở đây giữ nguyên như tệp mẫu.

```
DB_SERVER=.\SQLEXPRESS
DB_NAME=EcomDev
APP_DB_USER=mosa_app
APP_DB_PASSWORD=<mật khẩu tự đặt cho mosa_app>
JWT_SECRET=<chuỗi thứ nhất từ mục 4.3>
SECRETS_KEY=<chuỗi thứ hai từ mục 4.3>
ADMIN_EMAIL=<e-mail quản trị của bạn>
ADMIN_PASSWORD=<mật khẩu quản trị từ 12 ký tự>
AI_PROVIDER=gemini
AI_API_KEY=<khóa API, có thể để trống>
MAIL_HOST=localhost
MAIL_PORT=2525
MAIL_SSL=false
MAIL_FROM=shop@mosa.local
```

### 4.6 Cách B: cấu hình khi dùng Docker

Cách B không dùng `demo.env`. API chạy trong Docker và đọc cấu hình từ biến môi trường ghi sẵn trong `docker-compose.yml`: chuỗi kết nối, khóa JWT mẫu, địa chỉ web được phép gọi API và tài khoản quản trị mẫu. Các giá trị mẫu này công khai và chỉ dùng để phát triển. Mật khẩu quản trị mẫu nằm ở khóa `Seed__AdminPassword` trong tệp đó. Ở chế độ Development, API in toàn bộ nội dung e-mail ra log, đọc bằng `docker compose logs api`, nên không cần smtp4dev. Phần giao diện web của Cách B cấu hình bằng tệp `.env.local` (mục 5.4).

## 5. Tạo cơ sở dữ liệu, bật Row-Level Security và khởi động

### 5.1 Lệnh khởi động làm những gì

Lệnh ở mục 5.2 thực hiện lần lượt các việc sau.

1. Kiểm tra `dotnet`, `node`, `npm` có trong PATH và hai cổng 3000, 3001 còn trống.
2. Với `-Build`: chạy `dotnet publish` cho API vào `deploy\laptop\out\api`, rồi chạy `npm ci` (chỉ khi chưa có thư mục `frontend\node_modules`) và `npm run build` cho giao diện và chép kết quả sang `deploy\laptop\out\web`.
3. Với `-Setup`: chạy `Ecom.Api.dll setup` bằng quyền chủ cơ sở dữ liệu (Windows authentication). Bước này tạo cơ sở dữ liệu nếu chưa có, tạo SQL login ít quyền cho API, tạo các bảng, áp dụng chính sách Row-Level Security, nạp danh sách quyền, hai gói dịch vụ `trial` và `pro`, và tạo tài khoản quản trị nền tảng nếu e-mail đó chưa tồn tại.
4. Thử đăng nhập SQL bằng login của API.
5. Khởi động API (cổng 3001) và ứng dụng web (cổng 3000), mỗi thành phần trong một cửa sổ riêng. Khi cả hai trả lời, script in `MOSA is running.` và mở http://localhost:3000.

Bước setup chạy lại nhiều lần vẫn an toàn. Nó từ chối chạy trên cơ sở dữ liệu đã có bảng của ứng dụng khác, và không bao giờ đổi mật khẩu của một SQL login đã tồn tại.

### 5.2 Chạy hệ thống

Mở một cửa sổ PowerShell, và đảm bảo smtp4dev đang chạy ở cửa sổ khác (mục 4.4).

```powershell
cd C:\mosa\mosa-ecommerce-platform
Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass
.\deploy\laptop\start-demo.ps1 -Build -Setup
```

- `Set-ExecutionPolicy -Scope Process` chỉ có tác dụng trong cửa sổ PowerShell hiện tại.
- Lần đầu mất vài phút vì phải tải gói NuGet và npm. Đừng đóng cửa sổ trong lúc chờ.
- Hai cửa sổ API và web được mở ra phải để mở trong suốt thời gian dùng demo.

Lần sau chỉ cần `.\deploy\laptop\start-demo.ps1`. Dừng hệ thống bằng `.\deploy\laptop\stop-demo.ps1`. Chỉ thêm `-Build` khi bạn đổi mã nguồn, và chỉ thêm `-Setup` khi đổi script cơ sở dữ liệu.

**Màn hình khi chạy đúng.** Cửa sổ chạy script in lần lượt các dòng tiêu đề màu xanh lơ, mỗi dòng bắt đầu bằng `==`:

```
== Building the API (dotnet publish)
== Building the web app (npm run build)
== Copying the web build
== Database setup (idempotent: schema check, Row-Level Security, app login, reference data)
== Checking SQL login [mosa_app] on database [EcomDev]
== Starting the API (Production mode, least-privilege login)
== Starting the web server
== Checking (API -> database, then web -> API)

MOSA is running.
  Open: http://localhost:3000
  Emails: set MAIL_HOST in demo.env (for example smtp4dev, inbox at http://localhost:5000). With MAIL_HOST empty no e-mail is sent.
  Stop:  .\deploy\laptop\stop-demo.ps1
```

Giữa các dòng đó có nhiều dòng của `dotnet publish`, `npm ci`, `npm run build` và bước thiết lập cơ sở dữ liệu. Ba dòng `== Building ...` và `== Copying ...` chỉ xuất hiện khi chạy với `-Build` (hoặc khi chưa có bản build), dòng `== Database setup ...` chỉ xuất hiện khi chạy với `-Setup`. Với `-Lan`, script in thêm địa chỉ để mở bằng điện thoại. Sau dòng `MOSA is running.`, hai cửa sổ mới (API và web) đang mở và trình duyệt tự mở http://localhost:3000.

Nếu một dòng bắt đầu bằng `ERROR:` màu đỏ, script đã dừng. Thông báo đó nói rõ lỗi gì, tra nó ở mục 11. Nếu `MAIL_HOST` trống, script in thêm một dòng vàng bắt đầu bằng `Note: MAIL_HOST is empty`, nghĩa là hệ thống chạy nhưng không gửi được e-mail (mục 4.4).

### 5.3 Kiểm tra cơ sở dữ liệu

Thay `.\SQLEXPRESS`, `EcomDev` và `mosa_app` bằng giá trị trong `demo.env` của bạn.

```powershell
sqlcmd -S .\SQLEXPRESS -E -C -d EcomDev -Q "SELECT COUNT(*) AS so_bang FROM sys.tables"
sqlcmd -S .\SQLEXPRESS -E -C -d EcomDev -Q "SELECT name, is_enabled FROM sys.security_policies"
sqlcmd -S .\SQLEXPRESS -E -C -Q "SELECT name FROM sys.server_principals WHERE name = N'mosa_app'"
sqlcmd -S .\SQLEXPRESS -E -C -d EcomDev -i docs\check-rls.sql
```

Kết quả đúng:

- Lệnh 1 cho số bảng lớn hơn 0.
- Lệnh 2 có một dòng `tenant_policy` với `is_enabled` bằng 1.
- Lệnh 3 có đúng một dòng với tên SQL login của API.
- Lệnh 4 không có dòng dữ liệu nào, chỉ có `(0 rows affected)`. Mỗi dòng hiện ra là một bảng có `tenant_id` mà chưa được Row-Level Security bảo vệ.

Tùy chọn `-C` cho `sqlcmd` tin cậy chứng chỉ tự ký của SQL Server trên máy này (mục 2.4, bước 3). Nếu `sqlcmd` báo không nhận tùy chọn `-C`, bỏ `-C` đi.

### 5.4 Cách B: Docker cho API và cơ sở dữ liệu, Node.js cho giao diện

Cần Docker (Desktop hoặc Engine kèm Compose), Node.js 22 (hoặc 20) và Git. Ảnh SQL Server chỉ chạy trên CPU x64, nên máy Mac chip Apple có thể chạy không ổn định. Trên Windows, cài Docker Desktop bằng `winget install --id Docker.DockerDesktop -e`, khởi động lại máy nếu được yêu cầu, mở Docker Desktop và đợi đến khi nó báo Engine running. Kiểm tra bằng `docker --version` và `docker compose version`, cả hai phải in số phiên bản.

**Bước 1. Khởi động cơ sở dữ liệu và API** từ thư mục gốc của mã nguồn:

```bash
docker compose --profile full up --build sqlserver api
```

Lần đầu Docker tải ảnh SQL Server và build API. API tự chạy bước setup rồi mới khởi động, nên có thể mất vài phút. Khi log có dòng `Now listening on`, kiểm tra:

```bash
curl http://localhost:3001/api/health
```

Kết quả đúng có `"status":"ok"`.

**Bước 2. Khởi động giao diện** trong một cửa sổ terminal khác:

```bash
cd frontend
cp .env.example .env.local
npm ci
npm run dev
```

Trên PowerShell, thay `cp` bằng `Copy-Item`. Tệp `.env.example` đã trỏ giao diện tới `http://localhost:3001/api`, nên không cần sửa. Mở http://localhost:3000. Lần mở trang đầu tiên chậm vì chế độ dev biên dịch theo yêu cầu.

**Bước 3. Đăng nhập quản trị.** Tài khoản quản trị mẫu là `admin@example.com`, mật khẩu ghi ở khóa `Seed__AdminPassword` trong `docker-compose.yml`. E-mail do hệ thống gửi (link đăng ký cửa hàng, xác minh) được in ra log, xem bằng `docker compose logs -f api` và tìm dòng `[DEV MAIL]`.

**Dừng hệ thống:** nhấn Ctrl+C ở cả hai cửa sổ, rồi chạy `docker compose --profile full down`. Lệnh này giữ lại dữ liệu. Thêm `-v` nếu muốn xóa sạch cơ sở dữ liệu.

### 5.5 Nạp dữ liệu mẫu cho bốn cửa hàng (tùy chọn)

Script `tools\seed\seed-marketplace.mjs` tạo bốn cửa hàng, mỗi cửa hàng khoảng 150 sản phẩm có ảnh thật. Nó không cần e-mail vì tự ghi link đăng ký một lần vào cơ sở dữ liệu. Nguồn dữ liệu là Open Library (sách), Open Beauty Facts (mỹ phẩm), Cleveland Museum of Art Open Access (tranh in) và DummyJSON (đồ tổng hợp). Máy cần có Internet, và nên cắm điện, không để máy ngủ.

Điều kiện: hệ thống đang chạy theo Cách A (mục 5.2). Lệnh `invites` dùng `sqlcmd` với Windows authentication.

```powershell
$env:SEED_OWNER_PASSWORD = '<mật khẩu chủ cửa hàng mẫu, từ 12 ký tự>'
node tools\seed\seed-marketplace.mjs invites
node tools\seed\seed-marketplace.mjs run
```

- `invites` ghi bốn link đăng ký (hiệu lực 48 giờ) vào cơ sở dữ liệu. Nếu không chạy được `sqlcmd`, script in đường dẫn tệp `tools\seed\out\invites.sql`. Hãy mở tệp đó trong SSMS, chọn đúng cơ sở dữ liệu và bấm Execute.
- `run` đăng ký bốn cửa hàng, nâng lên gói Pro bằng tài khoản quản trị trong `demo.env`, rồi nạp sản phẩm, tồn kho và ảnh. Tài liệu `tools\seed\HUONG-DAN-SEED.md` ghi khoảng 15 đến 20 phút cho hai cửa hàng mới, nên bốn cửa hàng mất chừng 30 đến 40 phút.
- Có thể dừng bằng Ctrl+C và chạy lại đúng lệnh `run`. Script làm tiếp từ các tệp `tools\seed\out\progress-<cửa hàng>.json` và không tạo trùng.
- Muốn thử nhanh, thêm `--per-store 30` vào lệnh `run` để mỗi cửa hàng chỉ có 30 sản phẩm.
- Nếu không đặt `SEED_OWNER_PASSWORD`, script dùng mật khẩu mặc định ghi ở đầu tệp script. Hãy tự đặt mật khẩu của riêng bạn.
- Khi xong, tệp `tools\seed\out\seed-accounts.txt` liệt kê địa chỉ và e-mail chủ của từng cửa hàng. Tệp này có cả mật khẩu bạn đã đặt, nên đừng gửi cho người khác.

### 5.6 Dừng, chạy lại và cập nhật phiên bản mới

| Việc cần làm | Lệnh |
| --- | --- |
| Dừng hệ thống | `.\deploy\laptop\stop-demo.ps1` |
| Chạy lại sau khi tắt máy hoặc đóng cửa sổ | `.\deploy\laptop\stop-demo.ps1` (cho chắc), rồi `.\deploy\laptop\start-demo.ps1` (nhớ bật lại smtp4dev) |
| Chạy lại sau khi sửa `demo.env` | `stop-demo.ps1`, rồi `start-demo.ps1` (không cần `-Build`) |
| Lấy mã nguồn mới từ GitHub và chạy | `git pull`, rồi `stop-demo.ps1`, rồi `start-demo.ps1 -Build -Setup` |

Dữ liệu cửa hàng và đơn hàng nằm trong SQL Server, ảnh sản phẩm nằm trong thư mục `backend\src\Ecom.Api\storage`, nên cả hai vẫn còn sau khi dừng hoặc cập nhật. Lệnh `git pull` không chạm vào `deploy\laptop\demo.env` vì Git bỏ qua tệp này. Thêm `-Setup` khi cập nhật luôn an toàn vì bước thiết lập chạy lại được nhiều lần. Nếu `git pull` báo có thay đổi cục bộ chặn việc cập nhật, chạy `git status` để xem tệp nào bạn đã sửa.

Lưu ý: với `-Build`, script chỉ chạy `npm ci` khi chưa có thư mục `frontend\node_modules`. Nếu bản cập nhật đổi thư viện npm (tệp `frontend\package-lock.json` thay đổi), hãy xóa thư mục `frontend\node_modules` trước khi chạy `start-demo.ps1 -Build`.

### 5.7 Dọn dẹp và gỡ cài đặt

Chỉ làm khi muốn xóa hẳn demo khỏi máy. Các lệnh xóa dữ liệu không hoàn tác được.

1. Dừng hệ thống bằng `.\deploy\laptop\stop-demo.ps1`, rồi đóng cửa sổ smtp4dev.
2. Xóa cơ sở dữ liệu và SQL login của API. Đổi tên cho khớp với `demo.env` của bạn.

```powershell
sqlcmd -S .\SQLEXPRESS -E -C -Q "ALTER DATABASE EcomDev SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE EcomDev;"
sqlcmd -S .\SQLEXPRESS -E -C -Q "DROP LOGIN mosa_app;"
```

3. Xóa thư mục mã nguồn, ví dụ `Remove-Item -Recurse -Force C:\mosa`. Lệnh này xóa luôn `demo.env`, bản build và ảnh sản phẩm.
4. Gỡ công cụ nếu không dùng nữa: `winget uninstall --id Rnwood.Smtp4dev -e`, `winget uninstall --id OpenJS.NodeJS.22 -e`, `winget uninstall --id Microsoft.DotNet.SDK.8 -e`, `winget uninstall --id Git.Git -e`. SQL Server gỡ trong Cài đặt (Settings), Ứng dụng (Apps), mục Microsoft SQL Server 2022.

## 6. Chạy back end (API) và kiểm tra

### 6.1 Kiểm tra API đang chạy

Trong Cách A, script ở mục 5.2 đã khởi động API. Mở một cửa sổ PowerShell khác và chạy:

```powershell
Invoke-RestMethod http://127.0.0.1:3001/api/health
Invoke-RestMethod http://127.0.0.1:3001/api/health/live
```

Kết quả đúng:

- Lệnh thứ nhất in `status` bằng `ok` kèm thời gian máy chủ. Kết quả này chứng tỏ API kết nối được tới SQL Server.
- Lệnh thứ hai in `status` bằng `live`. Kết quả này chỉ cho biết tiến trình API còn sống.
- Nếu lệnh thứ nhất trả mã 503 với nội dung `database unavailable`, API chạy nhưng không vào được cơ sở dữ liệu. Kiểm tra `DB_SERVER`, `APP_DB_USER`, `APP_DB_PASSWORD` và dịch vụ SQL Server.

### 6.2 Xem nhật ký của API

Cửa sổ API hiển thị log trực tiếp. Script cũng ghi log vào một tệp để đọc lại sau khi đóng cửa sổ:

```powershell
Get-Content deploy\laptop\out\api.log -Wait -Tail 50
```

Một số dòng log hay gặp:

- `Mail provider not configured; message to ... was NOT sent`: `MAIL_HOST` đang trống. Làm theo mục 4.4.
- `Jwt:Secret must be set and at least 32 characters long`: `JWT_SECRET` quá ngắn hoặc để trống.
- Lỗi đăng nhập SQL của login ứng dụng: xem mục 11.

### 6.3 Chạy API bằng dotnet run (dành cho lập trình viên)

Cách này thay cho script khi cần gỡ lỗi. API chạy ở chế độ Development nên in toàn bộ nội dung e-mail ra cửa sổ, và dùng khóa phát triển mẫu. Tệp `backend\src\Ecom.Api\appsettings.Development.json` mang tên máy của tác giả, vì vậy hãy ghi đè chuỗi kết nối bằng biến môi trường. Không chạy cách này cùng lúc với script, vì cả hai dùng cổng 3001.

```powershell
cd backend
$env:ConnectionStrings__DefaultConnection = "Server=.\SQLEXPRESS;Database=EcomDev;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True;"
$env:ConnectionStrings__App = "Server=.\SQLEXPRESS;Database=EcomDev;User Id=mosa_app;Password=<mật khẩu của mosa_app>;MultipleActiveResultSets=true;TrustServerCertificate=True;"
$env:Seed__AdminEmail = "<e-mail quản trị>"
$env:Seed__AdminPassword = "<mật khẩu quản trị từ 12 ký tự>"
$env:DOTNET_SYSTEM_NET_DISABLEIPV6 = "1"
dotnet run --project src\Ecom.Api -- setup
dotnet run --project src\Ecom.Api
```

Lệnh `setup` chạy một lần để tạo cơ sở dữ liệu, login và dữ liệu tham chiếu. Lệnh `dotnet run` thứ hai khởi động API tại http://localhost:3001. Biến `DOTNET_SYSTEM_NET_DISABLEIPV6` tránh lỗi quá thời gian khi mạng quảng bá IPv6 nhưng không định tuyến IPv6, lỗi này làm trợ lý AI lúc nào cũng trả lời bằng thông báo dự phòng.

## 7. Chạy giao diện web và kiểm tra

### 7.1 Kiểm tra giao diện đang chạy

Trong Cách A, script đã khởi động ứng dụng web ở cổng 3000 cùng lúc với API. Ứng dụng web chỉ nhận kết nối từ chính máy này. Thêm `-Lan` vào lệnh `start-demo.ps1` nếu muốn điện thoại cùng Wi-Fi truy cập được.

```powershell
Invoke-RestMethod http://127.0.0.1:3000/proxy-api/health
(Invoke-WebRequest http://127.0.0.1:3000/login -UseBasicParsing).StatusCode
```

Kết quả đúng:

- Lệnh thứ nhất in `status` bằng `ok`. Đường `/proxy-api` là nơi ứng dụng web chuyển tiếp yêu cầu sang API, nên kết quả này chứng tỏ hai phần nối đúng với nhau.
- Lệnh thứ hai in `200`.
- Nếu lệnh thứ nhất báo lỗi 500, ứng dụng web chạy nhưng API thì chưa. Xem mục 6.

### 7.2 Mở các trang chính

| Địa chỉ | Trang |
| --- | --- |
| http://localhost:3000 | trang chủ chợ MOSA. Khi chưa có cửa hàng nào thì chưa có sản phẩm |
| http://localhost:3000/platform/login | đăng nhập quản trị nền tảng |
| http://localhost:3000/business | trang đầu cho chủ cửa hàng mới: nhập e-mail để nhận link đăng ký |
| http://localhost:3000/business/login | đăng nhập chủ cửa hàng |
| http://localhost:3000/login?tab=staff | đăng nhập nhân viên cửa hàng |
| http://localhost:3000/s/slug-cua-hang | trang bán hàng của một cửa hàng, thay `slug-cua-hang` bằng địa chỉ cửa hàng |

Nếu trang trắng hoặc báo lỗi mạng, nhấn Ctrl+Shift+R để tải lại không dùng bộ nhớ đệm rồi xem mục 11.

### 7.3 Build giao diện bằng tay

Bước này chỉ cần khi muốn kiểm tra riêng phần giao diện. Script `-Build` đã làm sẵn các bước này.

```powershell
cd frontend
npm ci
npm run typecheck
$env:NEXT_PUBLIC_API_URL = '/proxy-api'
$env:DEV_API_PROXY = 'http://127.0.0.1:3001'
npm run build
```

Kết quả đúng:

- `npm run typecheck` kết thúc mà không in lỗi nào.
- `npm run build` in `Compiled successfully`, rồi `Generating static pages` và bảng các trang. Số trang thay đổi theo phiên bản mã nguồn.

`npm run build` tải phông chữ Be Vietnam Pro từ Google Fonts, nên máy phải có Internet. Khi không truy cập được fonts.googleapis.com, bước build dừng với thông báo `Failed to fetch font`. Xem mục 11.

## 8. Tài khoản và các bước chạy thử theo từng vai trò

### 8.1 Các loại tài khoản

| Vai trò | Đăng nhập tại | Tài khoản lấy từ đâu |
| --- | --- | --- |
| Quản trị nền tảng | http://localhost:3000/platform/login | `ADMIN_EMAIL` và `ADMIN_PASSWORD` trong `demo.env`, do bước setup tạo |
| Chủ cửa hàng | http://localhost:3000/business/login | tự đăng ký (mục 8.3) hoặc tài khoản do script dữ liệu mẫu tạo (mục 8.8) |
| Nhân viên cửa hàng | http://localhost:3000/login?tab=staff | chủ cửa hàng tạo ở mục Nhân viên, mật khẩu tạm chỉ hiện một lần |
| Khách mua hàng | http://localhost:3000/s/slug-cua-hang | khách tự đăng ký, một tài khoản dùng được ở mọi cửa hàng |

Mỗi trang đăng nhập chỉ nhận đúng loại tài khoản của nó. Nếu dùng nhầm trang, hệ thống vẫn báo `Invalid email or password`, giống như khi sai mật khẩu. Mật khẩu dài từ 12 đến 128 ký tự.

### 8.2 Kịch bản 1: quản trị nền tảng

1. Mở http://localhost:3000/platform/login và đăng nhập bằng `ADMIN_EMAIL`, `ADMIN_PASSWORD`.
2. Xem danh sách cửa hàng. Danh sách trống khi chưa có cửa hàng nào.
3. Mở trang gói dịch vụ tại http://localhost:3000/platform/plans. Hệ thống có hai gói `trial` và `pro`.

Kết quả đúng: vào được trang quản trị nền tảng mà không cần e-mail.

### 8.3 Kịch bản 2: chủ cửa hàng đăng ký cửa hàng mới

Bước này cần smtp4dev đang chạy (mục 4.4).

1. Mở http://localhost:3000/business và nhập một địa chỉ e-mail cho chủ cửa hàng, ví dụ `owner@demo-shop.test`. smtp4dev không gửi thư ra ngoài nên địa chỉ không cần tồn tại thật.
2. Mở http://localhost:5000, chọn thư mới nhất và mở đường dẫn có dạng `http://localhost:3000/business/register?token=...`. Đường dẫn dùng một lần và hết hạn sau 48 giờ.
3. Điền biểu mẫu đăng ký:
   - loại hình kinh doanh và tên pháp lý (từ 2 ký tự), tên thương hiệu (không bắt buộc);
   - mã số thuế gồm 10 chữ số, ví dụ `0912345678`;
   - địa chỉ cửa hàng (slug) dài 3 đến 30 ký tự gồm chữ thường a-z, số và dấu gạch ngang, ví dụ `cua-hang-demo`;
   - số điện thoại bắt đầu bằng `0` hoặc `+84`;
   - mật khẩu từ 12 ký tự;
   - bắt buộc: một tệp JSON chứa ít nhất một sản phẩm, tối đa 1,5 MB. Bấm Download a sample file ngay trên biểu mẫu để tải tệp mẫu catalog-sample.json, rồi chọn lại tệp đó. Trường category của mỗi sản phẩm phải là tên hoặc slug của một danh mục cố định của nền tảng, nếu không sản phẩm được lưu nhưng không hiện trên trang chủ.
4. Gửi biểu mẫu. Hệ thống mở cửa hàng ở gói Trial, tối đa 50 sản phẩm và 3 nhân viên, tự đăng nhập cho bạn và nhập sản phẩm từ tệp JSON, rồi chuyển tới trang Xác minh doanh nghiệp. Nếu việc nhập có cảnh báo, trang báo cáo nhập hiện ra trước. Gói Pro cho phép tối đa 5000 sản phẩm và 20 nhân viên.
5. Bạn đã được đăng nhập sẵn sau khi đăng ký. Lần sau, đăng nhập tại http://localhost:3000/business/login. Trang quản trị `/dashboard` có các mục: Sản phẩm (biến thể, giá, ảnh), Tồn kho, Mã giảm giá, Cài đặt cửa hàng (phí vận chuyển, ngưỡng miễn phí vận chuyển), Nhân viên và vai trò, Xác minh doanh nghiệp.
6. Nếu dùng tệp mẫu, cửa hàng đã có hai sản phẩm kèm giá và tồn kho. Thêm sản phẩm ở mục Sản phẩm nếu cần cho kịch bản 3.

### 8.4 Kịch bản 3: khách mua hàng, thanh toán khi nhận hàng (COD)

1. Mở http://localhost:3000/s/cua-hang-demo (thay bằng slug của bạn).
2. Đăng ký tài khoản khách hàng. Thư xác minh e-mail hiện trong smtp4dev. Việc xác minh chỉ là lời nhắc, không chặn việc mua hàng.
3. Mở một sản phẩm, thêm vào giỏ, mở giỏ hàng, áp mã giảm giá nếu có và thanh toán bằng Cash on delivery. Bản demo chỉ dùng COD. Thanh toán trực tuyến qua VNPay hoặc MoMo cần tài khoản sandbox của từng cổng nên nằm ngoài phạm vi demo.
4. Mở mục đơn hàng của tôi để theo dõi trạng thái. Hủy một đơn đang chờ xử lý và kiểm tra tồn kho được hoàn lại trong trang quản trị của chủ cửa hàng.
5. Sau khi cửa hàng chuyển đơn sang Delivered, mở lại trang sản phẩm khi đang đăng nhập để viết đánh giá. Mỗi dòng đơn hàng chỉ được đánh giá một lần, kèm tối đa 6 ảnh hoặc một video dài tối đa 15 giây.

### 8.5 Kịch bản 4: chủ cửa hàng xử lý đơn và phân quyền nhân viên

1. Đăng nhập chủ cửa hàng, mở `/dashboard/orders` và đổi trạng thái đơn theo thứ tự Packed, Shipped, Delivered. Mỗi lần đổi, khách nhận một e-mail, xem trong smtp4dev. Thư xác nhận đơn được gửi ngay khi khách đặt hàng.
2. Mở `/dashboard/staff` (Nhân viên và vai trò). Tạo một nhân viên với một trong các vai trò có sẵn: Nhân viên CSKH, Nhân viên bán hàng và kho, Quản lý cửa hàng. Mật khẩu tạm chỉ hiện một lần, hãy ghi lại ngay.
3. Đăng nhập nhân viên tại http://localhost:3000/login?tab=staff. Hệ thống bắt đổi mật khẩu tạm ngay lần đầu.
4. Với vai trò bán hàng và kho, nút ở mục Tồn kho là Yêu cầu thay vì Áp dụng. Nhân viên gửi đề xuất tăng kho, số tồn chưa đổi cho đến khi chủ cửa hàng phê duyệt.
5. Đăng nhập lại bằng chủ cửa hàng, mở mục Đề xuất và phê duyệt, so sánh Hiện tại với Đề xuất rồi bấm Phê duyệt. Chủ cửa hàng không thể phê duyệt đề xuất do chính mình tạo.
6. Mở Nhật ký kiểm tra tại `/dashboard/audit`. Nhật ký ghi `change.requested` của nhân viên và `change.approved` của chủ cửa hàng.
7. Đăng nhập nhân viên và thử mở một mục ngoài quyền, ví dụ mã giảm giá. Hệ thống từ chối bằng lỗi 403.

### 8.6 Kịch bản 5: nhiều cửa hàng và cách ly dữ liệu

1. Đăng ký cửa hàng thứ hai bằng một e-mail khác (mục 8.3) và thêm vài sản phẩm khác.
2. Mở trang chủ http://localhost:3000. Trang chủ hiển thị sản phẩm của mọi cửa hàng đang hoạt động, nhóm theo danh mục cố định của nền tảng.
3. Đăng nhập chủ cửa hàng thứ nhất và mở `/dashboard/products`. Chỉ thấy sản phẩm của cửa hàng mình. Làm tương tự với chủ cửa hàng thứ hai.
4. Đăng nhập quản trị nền tảng. Tạm ngưng một cửa hàng: sản phẩm của cửa hàng đó biến mất khỏi trang chủ. Kích hoạt lại để hoàn tác.
5. Kiểm tra ở tầng cơ sở dữ liệu bằng lệnh `docs\check-rls.sql` ở mục 5.3. Kết quả phải trống.

### 8.7 Thứ tự gợi ý khi trình diễn

Kịch bản bảo vệ luận văn dùng các kịch bản trên theo thứ tự: khách mua hàng COD, trợ lý AI (mục 9), chủ cửa hàng, nhân viên và nhật ký, nhiều cửa hàng cùng cách ly dữ liệu. Buổi trình diễn kéo dài khoảng 20 phút. Bản mô tả chức năng chi tiết nằm trong tệp `docs\DEMO.md`.

### 8.8 Tài khoản của bốn cửa hàng mẫu

Nếu đã nạp dữ liệu mẫu ở mục 5.5, bốn chủ cửa hàng dưới đây đăng nhập được tại http://localhost:3000/business/login bằng mật khẩu bạn đã đặt trong biến `SEED_OWNER_PASSWORD`.

| Cửa hàng | Địa chỉ | E-mail chủ cửa hàng |
| --- | --- | --- |
| Nhà Sách Gió Mới | /s/sach-gio-moi | `owner.sach-gio-moi@seed.mosa.local` |
| Nhà Làm Đẹp Lụa | /s/nha-lam-dep-lua | `owner.nha-lam-dep-lua@seed.mosa.local` |
| Xưởng Họa | /s/xuong-hoa | `owner.xuong-hoa@seed.mosa.local` |
| Phố Tổng Hợp | /s/pho-tong-hop | `owner.pho-tong-hop@seed.mosa.local` |

### 8.9 Danh sách kiểm tra nhanh (khoảng 10 phút)

Làm lần lượt các dòng sau khi cài xong để chắc chắn mọi phần đều hoạt động. Mỗi dòng có kết quả đúng để đối chiếu.

| Bước | Việc làm | Kết quả đúng |
| --- | --- | --- |
| 1 | Mở http://localhost:3000 | trang chủ chợ MOSA hiện ra, không báo lỗi mạng. Khi chưa có cửa hàng thì chưa có sản phẩm |
| 2 | Kiểm tra API bằng lệnh ở mục 6.1 | lệnh thứ nhất in `status` bằng `ok` |
| 3 | Đăng nhập quản trị tại http://localhost:3000/platform/login | vào được trang quản trị nền tảng. Trang `/platform/plans` có hai gói `trial` và `pro` |
| 4 | Đăng ký một cửa hàng bằng tệp JSON mẫu (mục 8.3) | thư có link đăng ký hiện trong smtp4dev. Cửa hàng được tạo và tự đăng nhập, `/dashboard/products` có hai sản phẩm mẫu |
| 5 | Đặt một đơn COD bằng tài khoản khách (mục 8.4) | đơn hiện ở mục đơn hàng của khách và ở `/dashboard/orders` của chủ cửa hàng. Thư xác nhận đơn hiện trong smtp4dev |
| 6 | Đổi trạng thái đơn sang Packed (mục 8.5) | khách nhận thêm một thư trong smtp4dev |
| 7 | Hỏi MOSA AI về một sản phẩm (mục 9.3) | trợ lý trả lời kèm thẻ sản phẩm. Khi chưa có khóa API, trợ lý hiện thông báo dự phòng, và đó cũng là kết quả đúng |
| 8 | Chạy `docs\check-rls.sql` (mục 5.3) | không có dòng dữ liệu nào |

## 9. Trợ lý ảo MOSA AI

### 9.1 Trợ lý hoạt động như thế nào

Hệ thống không huấn luyện hay tinh chỉnh mô hình riêng. API gửi hội thoại cùng chỉ dẫn của cửa hàng tới một mô hình ngôn ngữ qua Internet (Gemini hoặc Anthropic). Khi cần dữ liệu, mô hình gọi các công cụ do API cung cấp để tra sản phẩm, giá, tồn kho, thời gian giao hàng, giỏ hàng và đơn hàng. Có 21 công cụ, trong đó 6 công cụ dành cho khách chưa đăng nhập. Máy chủ thực hiện các công cụ đó trong phạm vi từng cửa hàng, nên trợ lý của cửa hàng này không thấy dữ liệu của cửa hàng khác.

### 9.2 Lấy khóa API và bật trợ lý

Trợ lý cần Internet và một khóa API. Khóa là thông tin bí mật: không đưa lên GitHub, không chụp màn hình, không gửi cho người khác.

1. Mở https://aistudio.google.com/apikey bằng tài khoản Google và tạo một khóa API.
2. Dán khóa vào dòng `AI_API_KEY` trong `deploy\laptop\demo.env`, giữ `AI_PROVIDER=gemini`. Muốn dùng Anthropic thì đặt `AI_PROVIDER=anthropic` và dán khóa của Anthropic.
3. Khởi động lại hệ thống. Không cần `-Build` hay `-Setup`:

```powershell
.\deploy\laptop\stop-demo.ps1
.\deploy\laptop\start-demo.ps1
```

4. Kiểm tra khóa:

```powershell
.\deploy\laptop\test-ai.ps1
```

Script gọi trực tiếp từng mô hình ghi trong `demo.env`, rồi in mã HTTP, thời gian trả lời và thông báo lỗi của Google cho mỗi mô hình. Khóa không bao giờ được in ra. Thêm `-Apply` để script ghi vào `demo.env` thứ tự mô hình nhanh nhất và thời gian chờ 20 giây.

### 9.3 Thử trợ lý

1. Mở trang một cửa hàng, ví dụ http://localhost:3000/s/cua-hang-demo. Nút chat nằm trên mọi trang của cửa hàng. Cửa sổ chat có hai thẻ: MOSA AI và Nhân viên.
2. Hỏi về sản phẩm, ví dụ “Gợi ý cho mình một sản phẩm dưới 300.000 đồng”. Trợ lý chỉ trả lời từ kết quả tìm kiếm và hiện thẻ sản phẩm kèm ảnh, giá và liên kết.
3. Hỏi thời gian giao hàng, ví dụ “bao giờ nhận được hàng ở Quận 1?”. Chủ cửa hàng phải khai báo vùng giao và giờ chốt đơn trước tại `/dashboard/delivery`.
4. Đăng nhập rồi đặt hàng qua chat, ví dụ “đặt 1 sản phẩm X, giao cho Tên, số điện thoại, địa chỉ”. Trợ lý hiển thị bản tóm tắt do máy chủ viết. Đơn chỉ được tạo sau khi bạn gõ “xác nhận” ở tin nhắn kế tiếp. Đơn hiện ở mục Đơn hàng với ghi chú “Đặt qua trợ lý AI”.
5. Yêu cầu một việc trợ lý không làm được, như hoàn tiền hoặc hủy đơn, hoặc nhắn “cho mình nói chuyện với nhân viên”. Cuộc chat chuyển sang thẻ Nhân viên. Nhân viên trả lời tại `/dashboard/chat`.
6. Chủ cửa hàng đặt tên trợ lý và viết chỉ dẫn riêng cho cửa hàng tại `/dashboard/assistant`.

### 9.4 Khi không có khóa hoặc mô hình bận

- Không có khóa API: trợ lý trả lời bằng thông báo dự phòng và chuyển cuộc chat cho nhân viên. Các chức năng còn lại vẫn chạy bình thường.
- Mô hình chính bận: hệ thống thử lại, rồi chuyển sang mô hình dự phòng trong `GEMINI_FALLBACK_MODEL`, cuối cùng mới hiện thông báo dự phòng.
- Giới hạn: 30 tin nhắn chat mỗi phút cho mỗi địa chỉ IP và 500 câu trả lời của trợ lý mỗi ngày cho mỗi cửa hàng. Vượt mức ngày thì cuộc chat chuyển cho nhân viên.
- Tên mô hình trong tệp mẫu có thể không còn hiệu lực vào lúc bạn chạy. Khi đó đổi `GEMINI_MODEL` và `GEMINI_FALLBACK_MODEL` sang mô hình Gemini đang có trên Google AI Studio, rồi chạy lại `test-ai.ps1`.
- Trợ lý luôn hiện thông báo dự phòng và log API ghi `TaskCanceledException` tới `generativelanguage.googleapis.com`: mạng quảng bá IPv6 nhưng không định tuyến được. Script đã đặt `DOTNET_SYSTEM_NET_DISABLEIPV6=1` cho API. Hãy tăng `AI_TIMEOUT_SECONDS` hoặc đổi mạng.
- Trước buổi trình diễn trên mạng mới, mở khung chat một lần để chắc chắn trợ lý trả lời được.

## 10. Chạy kiểm thử tự động

Dự án có hai nhóm kiểm thử cho back end: unit test không cần cơ sở dữ liệu, và integration test chạy trên một cơ sở dữ liệu SQL Server thật. Mô hình ngôn ngữ được thay bằng bản giả trong mọi bài kiểm thử, nên không cần khóa API và không tốn phí. Cần .NET SDK 8 (mục 2.3).

### 10.1 Unit test

```powershell
cd backend
dotnet test Ecom.sln
```

Kết quả đúng: dòng tổng kết có `Failed: 0`. Khi chưa đặt biến `ECOM_TEST_APP_CS` (mục 10.2), các integration test được tính là `Skipped`, không phải lỗi.

### 10.2 Integration test

Các bài này ghi dữ liệu thử vào cơ sở dữ liệu, vì vậy hãy tạo một cơ sở dữ liệu riêng `EcomTest`, không dùng chung với cơ sở dữ liệu demo. SQL login của API (`mosa_app` ở ví dụ này) đã có từ mục 5.

```powershell
cd backend
$env:ConnectionStrings__DefaultConnection = "Server=.\SQLEXPRESS;Database=EcomTest;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True;"
$env:ConnectionStrings__App = "Server=.\SQLEXPRESS;Database=EcomTest;User Id=mosa_app;Password=<mật khẩu của mosa_app>;MultipleActiveResultSets=true;TrustServerCertificate=True;"
$env:Seed__AdminEmail = "test-admin@example.com"
$env:Seed__AdminPassword = "<mật khẩu từ 12 ký tự>"
dotnet run --project src\Ecom.Api -- setup
$env:ECOM_TEST_APP_CS = $env:ConnectionStrings__App
dotnet test Ecom.sln
```

Lệnh `setup` tạo cơ sở dữ liệu `EcomTest` và áp dụng Row-Level Security. Sau đó `dotnet test` chạy cả integration test. Một số bài kiểm tra việc cấm sửa nhật ký kiểm toán chỉ chạy khi chuỗi kết nối dùng SQL login, đúng như chuỗi trên.

Kết quả đúng: `Failed: 0` và số bài `Skipped` giảm so với mục 10.1.

### 10.3 Kiểm tra kiểu của giao diện

```powershell
cd frontend
npm ci
npm run typecheck
```

Kết quả đúng: lệnh kết thúc mà không in lỗi nào.

### 10.4 Mẫu gọi API

Thư mục `backend\http` chứa các tệp `.http` với yêu cầu mẫu cho từng nhóm chức năng (luồng bán hàng từ đăng ký cửa hàng đến đặt đơn, thanh toán qua cổng VNPay và MoMo, VIP và tích điểm). Tệp thanh toán cần dữ liệu sandbox của VNPay hoặc MoMo. Mở chúng bằng tiện ích REST Client của Visual Studio Code để gọi thử API đang chạy tại http://localhost:3001.

## 11. Xử lý sự cố

### 11.1 Lỗi khi cài và khởi động

| Triệu chứng | Nguyên nhân | Cách xử lý |
| --- | --- | --- |
| `Missing ...demo.env` | chưa tạo tệp cấu hình | làm mục 4.1 |
| Script báo thiếu hoặc sai một khóa | `demo.env` còn để trống, còn dấu `<` `>`, hoặc `JWT_SECRET` ngắn hơn 32 ký tự | điền đủ các khóa bắt buộc ở bảng mục 4.2 |
| `running scripts is disabled on this system` | PowerShell chặn script | chạy `Set-ExecutionPolicy -Scope Process -ExecutionPolicy Bypass` trong cùng cửa sổ rồi chạy lại script |
| `'dotnet' was not found in PATH` hoặc `node.exe was not found` | PATH chưa có công cụ. Cửa sổ web đôi khi báo ‘node’ is not recognized khi cửa sổ PowerShell cũ có PATH bị hỏng | mở cửa sổ PowerShell **mới**; nếu vẫn lỗi thì cài lại công cụ (mục 2.2) |
| `Port 3000 (or 3001) is already in use` | cửa sổ `dotnet run` hoặc `npm run dev` cũ, hoặc lần chạy trước chưa dừng | chạy `.\deploy\laptop\stop-demo.ps1`. Xem tiến trình đang giữ cổng bằng `Get-NetTCPConnection -LocalPort 3000 -State Listen` |
| `Failed to fetch font` khi build giao diện | máy không tới được `fonts.googleapis.com` | kiểm tra Internet, proxy, tường lửa rồi chạy lại với `-Build`. Build không chạy được khi máy hoàn toàn offline |
| `npm ci` hoặc `dotnet publish` lỗi mạng (ví dụ `NU1301`, `ETIMEDOUT`) | không tải được gói từ npm hoặc NuGet | kiểm tra Internet và proxy. Xóa thư mục `frontend\node_modules` nếu bị lỗi dở dang, rồi chạy lại `-Build` |
| `The API did not become healthy` | API chưa lên sau thời gian chờ, lần đầu có thể mất hơn một phút | đọc cửa sổ API hoặc `deploy\laptop\out\api.log`, sửa lỗi, chạy `stop-demo.ps1` rồi khởi động lại |
| Lệnh `winget` không được nhận ra | máy chưa có App Installer (Windows 10 bản cũ hoặc Windows Server) | cập nhật App Installer trong Microsoft Store, hoặc tải từng công cụ bằng liên kết ở mục 2.2 |
| `winget install` báo lỗi khi cài SQL Server, hoặc cài xong không thấy dịch vụ `MSSQL...` | gói SQL Server trên winget lỗi ở một số phiên bản | dùng bộ cài chính thức ở mục 2.4 (bước 0) |
| `NETSDK1045` khi chạy `dotnet publish` | máy chỉ có .NET SDK cũ hơn 8.0 | cài .NET SDK 8 (mục 2.2) rồi kiểm tra bằng `dotnet --list-sdks` |
| Hộp thoại Windows Defender Firewall hiện ra khi khởi động với `-Lan` | ứng dụng web mở cổng 3000 cho mạng nội bộ | chọn Private networks nếu muốn dùng điện thoại. Bỏ `-Lan` nếu chỉ dùng trên máy này |
| `Set-ExecutionPolicy` không có tác dụng và script vẫn bị chặn | máy do tổ chức quản lý, chính sách nhóm chặn script | thử `powershell -ExecutionPolicy Bypass -File .\deploy\laptop\start-demo.ps1 -Build -Setup`. Nếu vẫn bị chặn, dùng máy cá nhân |
| Lỗi khó hiểu khi build, hoặc báo đường dẫn quá dài | mã nguồn nằm trong thư mục có dấu cách, chữ có dấu hoặc đường dẫn dài (ví dụ trong OneDrive) | chuyển mã nguồn sang `C:\mosa` (mục 3) |

### 11.2 Lỗi SQL Server

| Triệu chứng | Nguyên nhân | Cách xử lý |
| --- | --- | --- |
| `The app login cannot sign in to SQL Server` | login cùng tên đã tồn tại với mật khẩu khác, hoặc chưa bật đăng nhập bằng SQL | đổi `APP_DB_USER` sang tên mới rồi chạy lại với `-Setup`. Hoặc bật xác thực hỗn hợp (mục 2.4) và khởi động lại dịch vụ SQL Server |
| `Database setup failed` | cơ sở dữ liệu khác trống, hoặc tài khoản Windows không đủ quyền | dùng cơ sở dữ liệu trống hoặc đổi `DB_NAME`. Làm mục 2.4, bước 4 để kiểm tra và cấp quyền sysadmin cho tài khoản Windows |
| Không kết nối được SQL Server (`network-related or instance-specific error`) | sai `DB_SERVER` hoặc dịch vụ SQL Server chưa chạy | kiểm tra tên instance bằng lệnh ở mục 2.4 và khởi động dịch vụ bằng `Start-Service 'MSSQL$SQLEXPRESS'` |
| `sqlcmd` báo chuỗi chứng chỉ không được tin cậy | bạn chạy lệnh `sqlcmd` thiếu `-C`. Bản `sqlcmd` mới mặc định mã hóa kết nối | thêm `-C` vào lệnh `sqlcmd` |
| Muốn làm lại từ đầu | dữ liệu demo bị lộn | chạy `stop-demo.ps1`, xóa cơ sở dữ liệu bằng SSMS (chuột phải, Delete, chọn Close existing connections) hoặc bằng lệnh `DROP DATABASE` ở mục 5.7, rồi chạy lại `start-demo.ps1 -Setup`. Giữ nguyên `APP_DB_PASSWORD`, vì setup không đổi mật khẩu của login đã có. Lệnh này xóa toàn bộ dữ liệu demo |

Muốn lưu trạng thái dữ liệu tốt để khôi phục nhanh, dùng `.\deploy\laptop\snapshot.ps1 -Save -Name ten-ban-luu` và `.\deploy\laptop\snapshot.ps1 -Restore -Name ten-ban-luu`. Chạy `stop-demo.ps1` trước khi khôi phục và `start-demo.ps1` sau khi khôi phục.

### 11.3 Lỗi khi dùng ứng dụng

| Triệu chứng | Nguyên nhân | Cách xử lý |
| --- | --- | --- |
| Giao diện báo đã gửi link đăng ký nhưng smtp4dev trống | smtp4dev chưa chạy, `MAIL_HOST` trống, hoặc `MAIL_PORT` khác cổng smtp4dev | làm mục 4.4, khởi động lại demo sau khi sửa `demo.env`, rồi yêu cầu gửi lại link. Log API có dòng `was NOT sent` khi `MAIL_HOST` trống |
| `This link is invalid or has expired` | link đã dùng, quá 48 giờ, hoặc sao chép thiếu | yêu cầu link mới tại http://localhost:3000/business |
| `Invalid email or password` | sai mật khẩu, e-mail không tồn tại, hoặc tài khoản đúng nhưng mở sai trang đăng nhập | dùng đúng trang theo bảng mục 8.1. Nhân viên phải đăng nhập ở thẻ Staff. Mật khẩu dài 12 đến 128 ký tự. Link đặt lại mật khẩu chỉ dùng được một lần |
| Quá nhiều yêu cầu (429) | giới hạn mỗi phút cho mỗi IP: 10 lần đăng nhập, 5 lần đăng ký, 10 yêu cầu đặt lại mật khẩu, 30 tin nhắn chat | chờ một phút rồi thử lại |
| Trợ lý luôn trả lời bằng thông báo dự phòng | thiếu khóa API, khóa sai, mô hình không còn, mạng chậm hoặc lỗi IPv6 | làm theo mục 9.2 và 9.4, bắt đầu bằng `test-ai.ps1` |
| Ảnh sản phẩm không hiện | thư mục lưu ảnh bị xóa hoặc đổi chỗ | ảnh nằm trong `backend\src\Ecom.Api\storage` (hoặc thư mục `STORAGE_PATH` nếu bạn đặt). Không xóa thư mục này khi muốn giữ ảnh |
| Sau khi sửa mã nguồn, giao diện vẫn như cũ | chưa build lại | chạy `stop-demo.ps1` rồi `start-demo.ps1 -Build`. Sửa `demo.env` thì chỉ cần khởi động lại, không cần `-Build` |

### 11.4 Cách gửi thông tin khi cần hỗ trợ

Khi báo lỗi, gửi kèm các thông tin dưới đây để người nhận chẩn đoán được ngay. Chạy các lệnh sau trong thư mục `mosa-ecommerce-platform` và gửi kết quả:

```powershell
git rev-parse --short HEAD
dotnet --list-sdks
node --version
Get-Content deploy\laptop\out\api.log -Tail 50
```

- Dòng lỗi đầy đủ (dòng bắt đầu bằng `ERROR:`), hoặc ảnh chụp cửa sổ PowerShell, cửa sổ API và cửa sổ web.
- Mục của tài liệu này mà bạn đang làm dở.

Trước khi gửi, che mật khẩu, khóa API và e-mail thật nếu chúng có trong ảnh hoặc nhật ký. Không gửi tệp `demo.env`.

### 11.5 Tài liệu liên quan

- Trong kho mã nguồn: `README.vi.md` và `README.md` (cài đặt tổng quát), `docs\DEPLOY-LAPTOP.md` (chạy trên laptop), `docs\DEMO.md` (kịch bản demo), `tools\seed\HUONG-DAN-SEED.md` (dữ liệu mẫu), `docs\SECURITY.md` (bảo mật), `docs\ARCHITECTURE.md` (kiến trúc), `docs\HUONG-DAN-CHAY-CONG-KHAI.md` (mở demo ra Internet tạm thời).
- smtp4dev: https://github.com/rnwood/smtp4dev/blob/master/docs/Installation.md (cách cài và chạy).

## Phụ lục A. Cổng, địa chỉ và thư mục

| Thành phần | Địa chỉ | Ghi chú |
| --- | --- | --- |
| Ứng dụng web | http://localhost:3000 | trình duyệt chỉ làm việc với cổng này. Chỉ nhận kết nối từ máy này, trừ khi khởi động với `-Lan` |
| API | http://127.0.0.1:3001, kiểm tra tại `/api/health` | chỉ nghe trên máy này |
| smtp4dev | giao diện http://localhost:5000, nhận thư ở cổng 2525 | chỉ cần để nhận e-mail đăng ký và thông báo đơn hàng |
| SQL Server | `.\SQLEXPRESS` (hoặc `.` với instance mặc định) | giá trị của `DB_SERVER` |

Các thư mục và tệp dưới đây sinh ra khi chạy. Git bỏ qua tất cả nên chúng không có trên GitHub.

| Đường dẫn | Nội dung |
| --- | --- |
| `deploy\laptop\demo.env` | cấu hình và bí mật của bạn |
| `deploy\laptop\out` | bản build (`api`, `web`), `api.log` và `pids.txt` |
| `deploy\laptop\snapshots` | ảnh sản phẩm được nén khi dùng `snapshot.ps1` (bản sao cơ sở dữ liệu nằm trong thư mục sao lưu của SQL Server) |
| `frontend\node_modules`, `frontend\.next` | thư viện npm và kết quả build giao diện |
| `backend\src\Ecom.Api\storage` | ảnh sản phẩm do cửa hàng tải lên |
| `tools\seed\out` | tệp tiến độ và danh sách tài khoản của script dữ liệu mẫu |

## Phụ lục B. Các lệnh hay dùng

Chạy trong thư mục `mosa-ecommerce-platform`.

| Việc cần làm | Lệnh |
| --- | --- |
| Chạy lần đầu | `.\deploy\laptop\start-demo.ps1 -Build -Setup` |
| Chạy các lần sau | `.\deploy\laptop\start-demo.ps1` |
| Dừng hệ thống | `.\deploy\laptop\stop-demo.ps1` |
| Mở cho điện thoại cùng Wi-Fi | `.\deploy\laptop\start-demo.ps1 -Lan` |
| Kiểm tra API | `Invoke-RestMethod http://127.0.0.1:3001/api/health` |
| Xem log API | `Get-Content deploy\laptop\out\api.log -Wait -Tail 50` |
| Kiểm tra khóa AI | `.\deploy\laptop\test-ai.ps1` |
| Lưu và khôi phục dữ liệu | `.\deploy\laptop\snapshot.ps1 -Save -Name ten-ban-luu` và `.\deploy\laptop\snapshot.ps1 -Restore -Name ten-ban-luu` |
| Kiểm tra Row-Level Security | `sqlcmd -S .\SQLEXPRESS -E -C -d EcomDev -i docs\check-rls.sql` |
| Nạp dữ liệu mẫu | `node tools\seed\seed-marketplace.mjs invites`, rồi `node tools\seed\seed-marketplace.mjs run` |
| Chạy kiểm thử back end | `cd backend`, rồi `dotnet test Ecom.sln` |
| Kiểm tra kiểu giao diện | `cd frontend`, rồi `npm run typecheck` |
| Cập nhật mã nguồn | `git pull`, rồi `stop-demo.ps1` và `start-demo.ps1 -Build -Setup` |
