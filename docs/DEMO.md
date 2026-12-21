# MOSA demo script

The step-by-step demo script for the defense (in Vietnamese, about 20 minutes, five scenarios, accounts table, pre-demo checklist, committee Q&A, known limits and troubleshooting) is kept as a shared document:

https://claude.ai/artifact/YRdc4CFeJvt8rH2Xo3fejK

Scenarios in order: 1) shopper buys with cash on delivery, 2) AI assistant, 3) store owner operations, 4) staff roles and audit log, 5) multiple stores and data isolation (platform admin).

Real online payment is out of scope for the demo; every order uses cash on delivery. Passwords are not written in any document: keep them separately.

The sections below are the original feature walkthrough, kept as a reference.

---

## Feature walkthrough (about 15 minutes)

Prepare: API on :3001, frontend on :3000, SMTP configured (or read the messages in the API log). Use a clean store name for the demo. After any `docs/upgrade-*.sql`, run `start-demo.ps1 -Setup` (or `dotnet run --project src/Ecom.Api -- setup`) and then `docs/check-rls.sql` in SSMS: it must return no rows.

## 1. Business owner (Seller Centre, business site)
1. On the public site click **Sell on MOSA**, enter an email. Open the email, follow the link (single use, 48 h).
2. Fill the registration form and attach the product JSON (download the sample from the form). The store opens at once on the Trial plan.
3. Dashboard: overview checklist, Products (variants, price, stock, add photos), Inventory, Coupons, Store settings (shipping fee, free-shipping threshold).
4. Staff & roles: create a role with limited permissions, add a staff member (temporary password is shown once).
5. Business verification: upload documents (reference only).

## 2. Shopper (public site)
1. Open `/`: a banner of promotions that slides by itself every 2 seconds (hover or the dots pause it), then products from every active store grouped by the platform's categories (the 12 biggest; there is no "Khác" block and no food or drink). No login needed. Pick a category in the search box (or press "View all" on a block) and combine it with a search word.
   Each card in the results names the seller (brand, then the registered business name), shows the stars, the number of orders the store has delivered and the first line of the description. Each category block on the home page ends with a "Xem thêm" tile that shows the number of products and opens that category, so the last row is always full.
2. **Register** (one account for all stores), open the verification email.
3. Open a store (click the seller name or a card). Its red header keeps the MOSA logo on the left; the logo and "Trang chủ" both go back to the marketplace home, "Cửa hàng" is the store's own home and the store name is the page title. Then open a product (photo gallery). Under the title are the stars and the seller block (brand, business name, orders delivered, store rating); further down are the reviews with a bar per star. Add to cart, apply coupon, checkout with Cash on delivery. The address is pre-filled on later orders.
4. My orders: follow status; cancel a pending order and show stock returning.
5. Reviews: once the store marks the order **Delivered**, open the product again while signed in. The review form appears for that order line (one review per line). Give stars and a comment, then either up to 6 photos or one video of at most 15 seconds (not both; a longer video or a wrong file type is refused with a message). The review shows the shopper's name masked ("N*** An") and a "Purchased" badge (Vietnamese: "Đã mua hàng").
5. My account: change name, phone, password.

## 3. Staff
1. **Sign in** -> Staff tab, change the temporary password.
2. Orders: Pending -> Packed -> Shipped -> Delivered. The customer receives an email for each step.
3. Show a 403 when staff opens something outside the role (for example coupons without the permission).
4. Customers > **Reviews**: filter by stars or "not answered yet", answer a review in public, hide or show it (hiding needs the product permission; a hidden review leaves the product page and the average).
5. **Staff propose, the owner approves** (batch 31). When adding a staff member, pick one of the ready-made roles: "Nhân viên CSKH" (answers customers), "Nhân viên bán hàng và kho" (runs orders, may propose), "Quản lý cửa hàng". Sign in as the sales-and-warehouse member (staff tab, `/login?tab=staff`): the menu has no Staff, AI or Reports; under **Inventory** the button reads "Yêu cầu" (request) instead of "Áp dụng" and sending "+20" only creates a proposal (the stock number does not move); under a product, "Đề xuất giá" does the same for a price. Under **Đề xuất và phê duyệt** the member sees only their own proposals and can withdraw them.
6. Sign in as the owner (`/business/login`): the Overview shows "Đề xuất cần xem" and a panel; open **Đề xuất và phê duyệt**, compare "Hiện tại / Đề xuất", write a note, **Phê duyệt** (the change is applied now and the audit log shows `change.requested` by the staff member and `change.approved` by the owner) or **Từ chối**. The owner cannot approve something they proposed themselves. VIP tier and points are computed by the rules, so staff only view them.
7. **Manage the team** (owner, Dashboard > Staff & roles): the table shows each person's last sign-in, last activity and number of actions in the last 7 days. **Lịch sử** (History) opens everything that person did, newest first, with pages; the role dropdown changes their role (with a confirmation) and **Tắt** switches the account off at once. In **Nhật ký hoạt động** (Audit log) the "Who" filter shows one person's entries, and the Area filter now includes sign-ins (`auth`), proposals (`change`), complaints, reviews, delivery and data. A staff reply in Customer chat is recorded as `chat.replied`, a sign-in as `auth.login`.

## 4. Platform admin
1. `/platform/login`: list tenants, suspend a store (it disappears from the marketplace), reactivate it.
2. Plans and the audit log.

## 5. AI assistant (on in every store)
1. The assistant is on in every store, so the chat button is on every store page with no set-up (a store cannot switch it off). Owner: Dashboard > AI assistant only sets the name ("MOSA AI" unless the owner picks another), the store's own guidance and whether visitors must sign in. The chat window has two tabs: "MOSA AI" (the assistant) and "Nhân viên" (the store's staff). If you rename it, keep a name that is clearly a helper, for example "Trợ lý Boy Fashion", not a person's name; names without "AI" get an extra "AI" badge.
2. Shopper asks in the chat, for example: "I need an outfit for a student party, under 500,000 VND, light colours". The assistant searches the store's products, applies the budget and answers from the results only.
3. Ask for something it cannot do (a refund, cancelling an order): it hands the chat to staff, who reply under Customer chat. Signed-in shoppers can also ask about their orders and points.
4. If the model is busy the assistant retries, switches to the fallback model, and finally shows the store's fallback message instead of an error.
5. Delivery times: Dashboard > Delivery times, set a cut-off hour and add zones (for example "Nội thành TP.HCM": Hồ Chí Minh, HCM, Sài Gòn; 1-2 days). A shopper asking "bao giờ nhận được hàng ở Quận 1?" gets the dates; "Try an address" on the same page shows what a customer would be told.
6. Ordering by chat: a signed-in shopper says "đặt 1 nón lưỡi trai màu đen, giao cho Trần Bình, 0987654321, 5 Nguyễn Huệ, Quận 1". The assistant shows a server-built summary (items, shipping, total, delivery date); the order (cash on delivery) is placed only after the shopper's next message confirms it ("xác nhận"). It shows up under Orders with the note "Đặt qua trợ lý AI".
7. Product cards: ask "gợi ý cho tôi một chiếc áo thun". The assistant says in a few words who supplies the products (brand and business name), and under its message the chat window shows a card for each product it named, with the picture, price, stars and the link "View product details". The cards are added by the server, not typed by the model, so the picture and the link always belong to a real product.
8. Complaints: the shopper reports a problem ("nón bị rách đường may"); the assistant files a ticket and gives its number. Staff handle it under Dashboard > Complaints (Start handling, then Resolve or Reject with an answer the shopper can read through the assistant).
9. Personal touch: an empty chat shows a welcome that names the assistant and the store, and one-tap questions (products, sales, delivery; for a signed-in shopper also orders and points; and a chip that opens the Staff tab). A signed-in shopper is greeted by name in the first reply, and the assistant can use the tier, points and what they bought before (for example the size) when it recommends something. It never repeats a phone number or an address. If the shopper's access token has expired, the chat window renews it and sends the message again instead of treating them as a guest.
10. Cart and "the same as last time" (signed-in shopper): add a product to the cart on the website, then ask "giỏ hàng của mình có gì?", "thanh toán giỏ hàng giúp mình" (the assistant turns the cart into a draft order, asks for delivery details, shows the server-built summary and places the order after "xác nhận"; the ordered items then leave the cart and the header badge updates) or "dọn sạch giỏ hàng" (the cart is emptied only when the shopper's own words ask for it; "xóa áo thun khỏi giỏ" does not empty it). After an order, say "đặt lại đơn gần nhất, giao về địa chỉ cũ": the items come from the latest order (sold-out ones are listed as left out), and the recipient, phone and address are copied by the server from that order. The assistant never sees the phone or address; the shopper checks them in the summary before confirming.
11. Talking to a person (the "Nhân viên" tab): the shopper can open the Staff tab and write straight to the team, with no assistant in between (also as a guest); the chip "Cho mình gặp nhân viên" under the welcome message opens that tab too. If the assistant itself brings the team in ("cho mình nói chuyện với nhân viên"), the whole conversation moves to the Staff tab and the MOSA AI tab starts clean, with a note pointing to the Staff tab. The team answers under Dashboard > Customer chat (reply, close, or hand back to the assistant). A dot on the chat button and on the Staff tab shows a reply the shopper has not read yet; the window checks for replies every few seconds. Every conversation with the team is kept: a signed-in shopper sees them all, oldest first with a date line and "đã đóng" on closed ones, on any device; a guest sees the ones started in this browser. A new chat with the assistant after a conversation with the team begins with a short quote of it, so the assistant can continue ("bạn hỏi về việc đổi size hôm trước") instead of asking everything again.
12. If the assistant always shows the fallback message and the API window logs `TaskCanceledException` for `generativelanguage.googleapis.com`, the network advertises IPv6 but does not route it. `start-demo.ps1` already sets `DOTNET_SYSTEM_NET_DISABLEIPV6=1` for the API. When you start the API by hand (`dotnet run`), run `$env:DOTNET_SYSTEM_NET_DISABLEIPV6 = "1"` in that window first. Before a live demo on a new network, open the chat once to check it answers.

## 6. Security talking points
Row-Level Security per tenant, token scopes (shopper token cannot call a store cart), refresh-token rotation, permission checks, rate limits, audit log.

## Say clearly in the defense
Out-of-scope items and untested areas are listed in `docs/BACKLOG.md` (returns, reconciliation, live payment sandbox, product attributes, evaluation of AI answers).
