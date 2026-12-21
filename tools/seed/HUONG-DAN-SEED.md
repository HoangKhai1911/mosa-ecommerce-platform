# Danh mục cố định của nền tảng và dữ liệu mẫu (4 cửa hàng, mỗi cửa hàng 150 sản phẩm có ảnh thật)

## 1. Danh mục cố định (patch #12)

MOSA không còn cho cửa hàng tự đặt tên danh mục. Cả nền tảng dùng một danh sách **35 danh mục cố định**
(`backend/src/Ecom.Domain/PlatformCategories.cs`), chia theo nhóm. Danh sách chỉ gồm hàng hóa có thể gửi đi và để được,
không có đồ ăn, đồ uống dùng ngay.

| Nhóm | Danh mục |
|---|---|
| Điện tử & công nghệ | Điện thoại, Máy tính bảng, Laptop, Phụ kiện điện thoại, Đồ điện tử |
| Nhà cửa & đời sống | Đồ gia dụng, Dụng cụ nhà bếp, Nội thất & trang trí, Tranh & poster |
| Thời trang | Áo nam, Quần nam, Áo nữ, Quần nữ, Váy đầm, Giày dép, Túi xách & ví, Đồng hồ, Trang sức, Kính mắt |
| Làm đẹp & sức khỏe | Mỹ phẩm & làm đẹp, Nước hoa, Sức khỏe & chăm sóc cá nhân |
| Mẹ bé, đồ chơi & thể thao | Mẹ & bé, Đồ chơi, Thể thao & dã ngoại |
| Sách & văn phòng phẩm | Sách văn học, Sách kinh tế & kỹ năng, Sách khoa học & lịch sử, Sách thiếu nhi, Sách nghệ thuật & đời sống, Văn phòng phẩm |
| Khác | Vali & du lịch, Xe cộ & phụ tùng, Đồ cho thú cưng, Quà tặng |

Quy tắc:
- Cửa hàng chỉ **chọn** danh mục trong danh sách (ô chọn ở form tạo sản phẩm và trang chi tiết sản phẩm). Gọi API tạo danh mục với tên lạ sẽ bị từ chối.
- Chợ (trang chủ, tìm kiếm, danh mục, danh sách cửa hàng) **chỉ hiện sản phẩm thuộc danh sách**. Sản phẩm chưa có danh mục hoặc có danh mục ngoài danh sách vẫn nằm trong cửa hàng (chủ cửa hàng thấy và sửa được) nhưng không lên chợ. Không còn mục "Khác".
- Tệp JSON/CSV khi đăng ký hoặc nhập dữ liệu có thêm trường `category` (tên hoặc slug, không phân biệt dấu và hoa thường). Sản phẩm có `category` sai hoặc thiếu vẫn được lưu, nhưng hệ thống báo danh sách "không hiển thị trên chợ" ngay sau khi nhập (kể cả ở màn hình đăng ký).
- Trang đăng ký có mục "Các danh mục nền tảng có thể dùng" để chủ cửa hàng biết ghi gì vào tệp.

## 2. Chuyển dữ liệu đang có sang danh mục mới

Điều kiện: đã áp dụng patch #12 và build lại (`deploy\laptop\start-demo.ps1 -Build`), MOSA đang chạy.

**Bước 0. Sao lưu** (lệnh dưới sửa tên danh mục và gộp danh mục cũ, không xóa sản phẩm):

    powershell -ExecutionPolicy Bypass -File deploy\laptop\snapshot.ps1 -Save -Name truoc-danh-muc

**Bước 1. Chuyển danh mục cũ vào danh sách cố định:**

    node tools\seed\seed-marketplace.mjs recategorize

Script đọc danh sách từ API, ghi `tools\seed\out\recategorize.sql` (UTF-16, có BOM) rồi chạy bằng `sqlcmd` với DB_SERVER, DB_NAME trong `demo.env`.
Nếu máy chưa có sqlcmd, mở file đó trong SSMS, chọn đúng cơ sở dữ liệu và bấm Execute. Kết quả là bảng cho từng cửa hàng:
tổng số sản phẩm và số sản phẩm hiển thị được trên chợ. Việc nó làm:
- Đổi nhóm sách cũ (Tiểu thuyết, Tiểu sử và hồi ký → Sách văn học; Kinh doanh, Tâm lý học → Sách kinh tế & kỹ năng; Khoa học, Lịch sử → Sách khoa học & lịch sử; Ẩm thực, Nghệ thuật, Du lịch → Sách nghệ thuật & đời sống).
- Gộp vài tên viết khác (Nội thất trang trí, Đồng hồ trang sức, Áo thun, Hoa quà tặng, Sách văn phòng phẩm) vào danh mục chuẩn.
- Đặt lại tên và thứ tự theo danh sách chuẩn.
Danh mục nào không thuộc danh sách (đồ ăn, đồ uống, "Khác", "Thời trang", "Phụ kiện"...) được để nguyên, sản phẩm trong đó đơn giản là không lên chợ.

**Bước 2. Tạm ngưng 2 cửa hàng đồ ăn và đồ uống cũ** (đảo ngược được, không xóa gì):

    node tools\seed\seed-marketplace.mjs retire

## 3. Hai cửa hàng thay thế và cách nạp dữ liệu

| Cửa hàng | Địa chỉ | Dữ liệu và ảnh lấy từ | Danh mục |
|---|---|---|---|
| Nhà Sách Gió Mới | /s/sach-gio-moi | Open Library (bìa sách thật) | 5 danh mục sách |
| Phố Tổng Hợp | /s/pho-tong-hop | DummyJSON (điện tử, gia dụng, thời trang) | Điện thoại, Laptop, Đồng hồ, Giày dép, Mỹ phẩm & làm đẹp... |
| **Nhà Làm Đẹp Lụa** (mới) | /s/nha-lam-dep-lua | Open Beauty Facts (ảnh bao bì thật) | Mỹ phẩm & làm đẹp, Nước hoa, Sức khỏe & chăm sóc cá nhân |
| **Xưởng Họa** (mới) | /s/xuong-hoa | Cleveland Museum of Art Open Access (tranh và hiện vật CC0) | Tranh & poster, Nội thất & trang trí |

Script bỏ qua mọi sản phẩm không thuộc danh mục cố định (ví dụ nhóm "groceries" của DummyJSON) và chỉ tạo sản phẩm khi tải được ảnh.
Tên sản phẩm giữ nguyên tiếng Anh theo nguồn, mô tả, giá (VND) và biến thể là tiếng Việt. Trong luận văn nên ghi rõ đây là dữ liệu mẫu từ các nguồn mở trên.

**Bước 3. Tạo liên kết đăng ký một lần trong cơ sở dữ liệu:**

    node tools\seed\seed-marketplace.mjs invites

(Giống trước: dùng sqlcmd hoặc mở `tools\seed\out\invites.sql` trong SSMS. Liên kết hết hạn sau 48 giờ.)

**Bước 4. Nạp dữ liệu:**

    node tools\seed\seed-marketplace.mjs run

- Hai cửa hàng cũ (sách, tổng hợp) đã đủ sản phẩm nên script chỉ kiểm tra rồi bỏ qua. Hai cửa hàng mới mất khoảng 15–20 phút.
- Cửa hàng mỹ phẩm tìm kiếm chậm có chủ ý (khoảng 2 phút đầu) vì Open Beauty Facts yêu cầu truy vấn nhẹ nhàng.
- Giữ máy cắm điện, không để máy ngủ, không đóng cửa sổ API. API giới hạn 120 yêu cầu mỗi phút cho mỗi địa chỉ IP.
- Có thể dừng bằng Ctrl+C và chạy lại đúng lệnh trên: script làm tiếp từ `tools\seed\out\progress-<cửa hàng>.json`, không tạo trùng.
- Chạy một cửa hàng: thêm `--only xuong-hoa`. Đổi số lượng: `--per-store 160`.
- `tools\seed\out\seed-accounts.txt` ghi email và mật khẩu chủ cửa hàng (mật khẩu mặc định ở đầu script, đổi bằng `$env:SEED_OWNER_PASSWORD='...'`).

### Sửa danh mục của sách đã có (patch #14)
Open Library gắn nhãn "business", "science", "history" cho cả tiểu thuyết, nên Nhà Sách Gió Mới có nhiều sách nằm sai kệ (ví dụ "Alice's Adventures in Wonderland" trong Kinh tế & kỹ năng). Lệnh dưới đây đọc chủ đề thật của từng cuốn trên Open Library rồi chuyển sang đúng danh mục (thiếu nhi, văn học, kinh tế & kỹ năng, khoa học & lịch sử, nghệ thuật & đời sống). Không xóa hay tạo sản phẩm, chỉ đổi danh mục (khoảng 2 đến 3 phút):

    node tools\seed\seed-marketplace.mjs fixbooks

Cần file `tools\seed\out\progress-sach-gio-moi.json` (có sau lần chạy `run` trên máy này). Các lần nạp sách mới về sau đã loại tiểu thuyết khỏi các chủ đề phi hư cấu.

## 4. Sau khi chạy xong
1. Báo mình để kiểm tra lại trang chủ, tìm kiếm, danh mục, trang cửa hàng, đặt hàng thử và việc cách ly dữ liệu giữa các cửa hàng.
2. Sau đó mới dọn dữ liệu test và chụp snapshot (`snapshot.ps1 -Save`).
3. Làm lại từ đầu: `snapshot.ps1 -Restore -Name truoc-danh-muc` (chạy `stop-demo.ps1` trước, rồi `start-demo.ps1` sau) rồi xóa thư mục `tools\seed\out`.

## 5. Xử lý sự cố
- "Cannot read the platform category list": chưa build lại API với patch #12 (`start-demo.ps1 -Build`).
- "Is the API running": chưa chạy `start-demo.ps1`.
- "cannot register ... cannot sign in": liên kết đã dùng hoặc hết hạn, chạy lại bước 3.
- "Rate limit reached": bình thường, script tự chờ rồi chạy tiếp.
- "beauty: ... skipped" hoặc "art: ... skipped" (Xưởng Họa lấy dữ liệu từ Cleveland Museum of Art; nguồn Art Institute of Chicago bị Cloudflare chặn nên không dùng nữa): nguồn dữ liệu tạm lỗi, script vẫn chạy với phần còn lại; chạy lại sau ít phút nếu số sản phẩm chưa đủ.
- Sản phẩm báo "photo could not be downloaded" hoặc bị bỏ qua: nguồn ảnh tạm lỗi, script tự lấy sản phẩm khác cho đủ số lượng.
