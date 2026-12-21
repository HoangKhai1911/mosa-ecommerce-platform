# Đặc tả use case

Tác nhân: **PA** Chủ hệ thống (Platform Admin), **TO** Chủ doanh nghiệp, **ST** Nhân viên, **CU** Khách hàng,
**VIP** Khách hàng VIP (là Khách hàng có hạng thành viên, không thêm quyền hệ thống), **AI** Trợ lý AI (tác nhân hệ thống).
Chủ doanh nghiệp có quyền của vai trò "Chủ doanh nghiệp" gồm toàn bộ quyền tenant; nhân viên chỉ có quyền được cấp.

| Mã | Use case | Tác nhân chính | Tác nhân phụ | Quyền cần có | Giai đoạn |
|---|---|---|---|---|---|
| UC01 | Đăng ký doanh nghiệp qua link email (kèm file JSON sản phẩm), cửa hàng mở ngay, tải hồ sơ KYB để tham chiếu | TO | | (công khai), `company.write` | GĐ1B (đã hoàn thiện) |
| UC02 | Xem hồ sơ KYB và khóa gian hàng nếu hồ sơ sai (không có bước duyệt trước khi mở) | PA | TO | `platform.tenant.review` | GĐ1B |
| UC03 | Khóa / mở khóa / chấm dứt gian hàng | PA | TO | `platform.tenant.suspend` | GĐ1C |
| UC04 | Chọn gói, thanh toán thuê bao, gia hạn | TO | PA | `platform.plan.manage` (PA), TO tự thanh toán | GĐ1B |
| UC05 | Quản lý hồ sơ và dữ liệu doanh nghiệp (chi nhánh, kho, chính sách) | TO | | `company.write`, `branch.manage`, `warehouse.manage` | GĐ1C |
| UC06 | Tạo vai trò, phân quyền, mời nhân viên | TO | | `role.manage`, `staff.manage` | GĐ1 |
| UC07 | Cấp quyền hỗ trợ có thời hạn cho Platform Admin (ngoài phạm vi đồ án) | TO | PA | `company.write` | GĐ1C |
| UC08 | Xuất / nhập dữ liệu doanh nghiệp | TO | | `data.export`, `data.import` | GĐ1C |
| UC09 | Quản lý sản phẩm, biến thể, tồn kho (trực tiếp) | TO | | `product.write`, `warehouse.manage` | GĐ2 |
| UC10 | Xem sản phẩm công khai, tạo một tài khoản dùng chung cho mọi cửa hàng, thêm giỏ hàng, đặt hàng | CU, VIP | | (xem: công khai; mua: đã đăng nhập) | GĐ2 |
| UC11 | Thanh toán đơn (VNPay, VietQR, COD) | CU, VIP | TO (cấu hình) | `payment.config` (TO) | GĐ2B |
| UC12 | Theo dõi đơn hàng, nhận email khi đơn đổi trạng thái | CU, VIP | | | GĐ2 |
| UC13 | Xử lý đơn hàng (đóng gói, giao) | ST, TO | | `order.read`, `order.update` | GĐ2 |
| UC14 | Yêu cầu hoàn tiền (không gồm đổi trả hàng hóa/RMA) | CU, VIP, AI | ST | `refund.request` | GĐ2B |
| UC15 | Duyệt và thực hiện hoàn tiền (có hạn mức, tách nhiệm vụ) | ST, TO | | `refund.approve`, `refund.execute` | GĐ2B |
| UC16 | Đối soát thanh toán, COD (ngoài phạm vi đồ án) | TO, ST | | `settlement.read` | GĐ2B |
| UC17 | Chat với trợ lý AI (hỏi đáp, tư vấn, tra đơn) | CU, VIP | AI | | GĐ4 |
| UC18 | Chuyển giao hội thoại cho nhân viên (handoff) | AI | ST | | GĐ4 |
| UC19 | Trả lời khách trong hộp thư CSKH | ST | CU | `chat.reply` | GĐ4 |
| UC20 | Cấu hình AI, kho tri thức, giọng điệu | TO | AI | `ai.configure` | GĐ4 |
| UC21 | Giám sát chi phí AI toàn nền tảng | PA | | `platform.audit.read` | GĐ4 |
| UC22 | Cấu hình chương trình thân thiết (hạng, điểm, quyền lợi) | TO | | `loyalty.manage` | GĐ2C |
| UC23 | Hưởng quyền lợi hạng, tích và đổi điểm | VIP | | | GĐ2C |
| UC24 | Điều chỉnh điểm, cấp hạng thủ công (vai trò mẫu của nhân viên chỉ xem: hạng và điểm tự tính theo quy tắc) | TO | | `loyalty.adjust` | GĐ2C |
| UC25 | Xem báo cáo doanh thu, hạng, điểm | TO | | `report.read`, `customer.segment.read` | GĐ3 |
| UC26 | Xem audit log | PA, TO | | `platform.audit.read`, `audit.read` | GĐ1 |
| UC27 | Gửi đề xuất thay đổi sản phẩm, giá, tồn kho (nhập kho), mã giảm giá | ST | TO | `change.request` (+ `product.read` hoặc `promotion.read`) | GĐ6 |
| UC28 | Xem, phê duyệt hoặc từ chối đề xuất; phê duyệt thì hệ thống áp dụng thay đổi | TO | ST | `change.approve` (+ quyền ghi tương ứng) | GĐ6 |
| UC29 | Theo dõi hoạt động của từng nhân viên (đăng nhập gần nhất, hoạt động gần nhất, lịch sử thao tác), lọc nhật ký theo người, đổi vai trò hoặc khóa tài khoản nhân viên | TO | ST | `staff.manage`, `audit.read` | GĐ6 |

## Quan hệ giữa use case
- UC02 «extend» thành `needs_info` rồi quay lại UC01 (nộp bổ sung).
- UC27 gửi payload đúng như thân yêu cầu của thao tác trực tiếp (UC09) và được kiểm tra như thao tác đó ngay khi gửi; UC28 «include» quy tắc người đề xuất ≠ người duyệt và «include» UC09 (áp dụng qua cùng một service, nên hạn mức gói, SKU duy nhất, tồn kho không thấp hơn lượng đã giữ vẫn được kiểm tra).
- UC29 «include» UC26: lịch sử của một người là các dòng nhật ký có người thực hiện là người đó. Mọi thao tác ghi của nhân viên (UC09, UC13, UC15, UC19, UC27 ...) và mỗi lần đăng nhập đều để lại một dòng nhật ký; thao tác chỉ đọc và đăng nhập sai không được ghi.
- UC14 «include» kiểm tra chính sách đổi trả; UC15 «include» kiểm tra hạn mức duyệt và quy tắc người tạo ≠ người duyệt.
- UC17 «extend» UC18 khi khách giận dữ, yêu cầu hoàn tiền hoặc độ tin cậy thấp.
- UC10 và UC11 «include» tính giá và quyền lợi hạng ở backend (UC23).
- VIP «generalization» Khách hàng: kế thừa mọi use case của Khách hàng.
- AI không có use case duyệt/thực hiện hoàn tiền, cấp hạng, cộng điểm, đổi giá (ràng buộc thiết kế).

## Ghi chú cập nhật (11/2026)
- Cổng công khai chỉ dành cho khách hàng và nhân viên; doanh nghiệp đăng ký ở site doanh nghiệp (nút "Sell on Storefront" mở hộp thoại liên hệ, chân trang có "Seller Centre").
- Nhân viên không tự đăng ký: chủ doanh nghiệp tạo tài khoản với mật khẩu tạm, nhân viên phải đổi mật khẩu ở lần đăng nhập đầu.
- UC07, UC16, RMA và thanh toán gói thuê bao thật nằm ngoài phạm vi; xem `docs/BACKLOG.md`.
- Vai trò mẫu tạo sẵn cho mọi cửa hàng: Nhân viên CSKH, Nhân viên bán hàng và kho, Quản lý cửa hàng (không vai trò nào có quyền ghi trực tiếp lên sản phẩm, tồn kho, mã giảm giá). Vai trò Chủ doanh nghiệp mặc nhiên có mọi quyền (kể cả quyền mới thêm sau này).
