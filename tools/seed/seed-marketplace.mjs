#!/usr/bin/env node
/*
  MOSA demo-data seeder: opens 4 extra stores and fills each with 150+ products that have real photos.
  Every product goes into one of the platform's FIXED categories (read from the API, GET /market/platform-categories);
  a product whose category is not on that list is never created.

    node tools/seed/seed-marketplace.mjs invites         step 1: prepare the one-time registration links in the database
    node tools/seed/seed-marketplace.mjs run             step 2: register the stores, upgrade them to Pro, load products, stock and photos
    node tools/seed/seed-marketplace.mjs recategorize    move categories created before the fixed list into it (needs sqlcmd / SSMS; back up first)
    node tools/seed/seed-marketplace.mjs retire          suspend the two earlier food and drink stores (reversible, nothing is deleted)
    node tools/seed/seed-marketplace.mjs fixbooks        move the books already in Nhà Sách Gió Mới to the right book category and rewrite their descriptions (no unreliable year/topic); add --dry to only print the result

  Options:  --per-store 150   products per store (default 150)
            --only <slug>     work on one store only (invites, run)
            --api <url>       API base (default http://127.0.0.1:3001/api, the API started by start-demo.ps1)
            --gap <ms>        minimum pause between API calls (default 560, keeps under the 120 requests/minute limit)

  Needs Node 18+ and Internet. Data sources (free, no key): Open Library (books), Open Beauty Facts (cosmetics and personal care),
  Cleveland Museum of Art Open Access (artwork for art prints, CC0), DummyJSON (electronics, home, fashion).
  The run can be repeated safely: it resumes from tools/seed/out/progress-<slug>.json.
*/
import { readFileSync, writeFileSync, mkdirSync, existsSync } from 'node:fs';
import { execFileSync } from 'node:child_process';
import { createHash } from 'node:crypto';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const HERE = path.dirname(fileURLToPath(import.meta.url));
const ROOT = path.resolve(HERE, '..', '..');
const OUT = path.join(HERE, 'out');
mkdirSync(OUT, { recursive: true });

const args = process.argv.slice(2);
const cmd = args[0];
const opt = (name, def) => {
  const i = args.indexOf('--' + name);
  return i >= 0 && args[i + 1] !== undefined && !args[i + 1].startsWith('--') ? args[i + 1] : def;
};

function readEnvFile(file) {
  const env = {};
  if (!existsSync(file)) return env;
  for (const raw of readFileSync(file, 'utf8').split(/\r?\n/)) {
    const line = raw.trim();
    if (!line || line.startsWith('#')) continue;
    const i = line.indexOf('=');
    if (i < 1) continue;
    env[line.slice(0, i).trim()] = line.slice(i + 1).trim();
  }
  return env;
}
const demoEnv = readEnvFile(path.join(ROOT, 'deploy', 'laptop', 'demo.env'));

const API = String(opt('api', process.env.SEED_API ?? 'http://127.0.0.1:3001/api')).replace(/\/$/, '');
const OWNER_PASSWORD = process.env.SEED_OWNER_PASSWORD ?? 'Mosa-Demo-2026!';
const ADMIN_EMAIL = process.env.SEED_ADMIN_EMAIL ?? demoEnv.ADMIN_EMAIL ?? 'admin@example.com';
const ADMIN_PASSWORD = process.env.SEED_ADMIN_PASSWORD ?? demoEnv.ADMIN_PASSWORD ?? 'ChangeMe!12345';
const PER_STORE = Number(opt('per-store', '150'));
const ONLY = opt('only', null);
const GAP_MS = Number(opt('gap', '560'));
const SEARCH_PAUSE_MS = Number(process.env.SEED_SEARCH_PAUSE ?? 6000); // Open Beauty Facts asks clients to search gently
const SRC = {
  dummyjson: process.env.SEED_SRC_DUMMYJSON ?? 'https://dummyjson.com',
  beauty: process.env.SEED_SRC_BEAUTY ?? 'https://world.openbeautyfacts.org',
  art: process.env.SEED_SRC_ART ?? 'https://openaccess-api.clevelandart.org/api',
  books: process.env.SEED_SRC_BOOKS ?? 'https://openlibrary.org',
  covers: process.env.SEED_SRC_COVERS ?? 'https://covers.openlibrary.org',
};

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
const log = (...a) => console.log(new Date().toLocaleTimeString('vi-VN'), ...a);
const sha256 = (s) => createHash('sha256').update(s).digest('hex');
const rnd = (key, salt, n) => parseInt(createHash('md5').update(key + '|' + salt).digest('hex').slice(0, 8), 16) % n;
const roundK = (n) => Math.max(1000, Math.round(n / 1000) * 1000);
const clip = (s, n) => (s.length > n ? s.slice(0, n - 1).trimEnd() + '…' : s);

// ------------------------------------------------------------------ stores
const STORES = [
  { key: 'books', slug: 'sach-gio-moi', brand: 'Nhà Sách Gió Mới', legal: 'Công ty TNHH Nhà Sách Gió Mới', tax: '0911000001', phone: '0901234501', token: 'seed-books-f1e3049b053993cc90ff85cb6b39f5db', load: loadBooks },
  { key: 'beauty', slug: 'nha-lam-dep-lua', brand: 'Nhà Làm Đẹp Lụa', legal: 'Công ty TNHH Mỹ Phẩm Nhà Làm Đẹp Lụa', tax: '0911000005', phone: '0901234505', token: 'seed-beauty-c3d38477f364f0ea90c94abd8ed34273', load: loadBeauty },
  { key: 'art', slug: 'xuong-hoa', brand: 'Xưởng Họa', legal: 'Công ty TNHH Tranh In Xưởng Họa', tax: '0911000006', phone: '0901234506', token: 'seed-art-b00e24ba8778201a75a13f36151247b5', load: loadArt },
  { key: 'general', slug: 'pho-tong-hop', brand: 'Phố Tổng Hợp', legal: 'Công ty TNHH Thương Mại Phố Tổng Hợp', tax: '0911000004', phone: '0901234504', token: 'seed-general-7d0fb44920b939cfcef771ec3bb3ff25', load: loadGeneral },
].map((s) => ({ ...s, email: `owner.${s.slug}@seed.mosa.local` }));
const selected = () => STORES.filter((s) => !ONLY || s.slug === ONLY);

// ------------------------------------------------------------------ external data
async function getJson(url, tries = 3) {
  let last;
  for (let i = 0; i < tries; i++) {
    try {
      const res = await fetch(url, { headers: { 'User-Agent': 'MOSA-demo-seeder/1.0 (graduation thesis)', Accept: 'application/json' }, signal: AbortSignal.timeout(30000) });
      if (!res.ok) throw new Error('HTTP ' + res.status);
      return await res.json();
    } catch (e) { last = e; if (i < tries - 1) await sleep(1500 * (i + 1)); }
  }
  throw new Error(`Could not read ${url}: ${last?.message ?? last}`);
}

function sniff(b) {
  if (b.length >= 3 && b[0] === 0xff && b[1] === 0xd8 && b[2] === 0xff) return { ext: '.jpg', type: 'image/jpeg' };
  if (b.length >= 8 && b[0] === 0x89 && b[1] === 0x50 && b[2] === 0x4e && b[3] === 0x47) return { ext: '.png', type: 'image/png' };
  if (b.length >= 12 && b.toString('latin1', 0, 4) === 'RIFF' && b.toString('latin1', 8, 12) === 'WEBP') return { ext: '.webp', type: 'image/webp' };
  return null;
}

/** First URL that gives a JPEG/PNG/WebP of a sensible size (the server accepts up to 3 MB). */
async function fetchImage(urls) {
  for (const url of urls) {
    try {
      const res = await fetch(url, { headers: { 'User-Agent': 'MOSA-demo-seeder/1.0 (graduation thesis)' }, signal: AbortSignal.timeout(30000) });
      if (!res.ok) continue;
      const buf = Buffer.from(await res.arrayBuffer());
      const kind = sniff(buf);
      if (!kind || buf.length < 1500 || buf.length > 2_900_000) continue;
      return { buf, ...kind };
    } catch { /* try the next URL */ }
  }
  return null;
}

function interleave(groups) {
  const lists = [...groups.values()];
  const out = [];
  for (let i = 0; lists.some((l) => i < l.length); i++) for (const l of lists) if (i < l.length) out.push(l[i]);
  return out;
}
function dedupeByName(list) {
  const seen = new Set();
  return list.filter((c) => { const k = c.name.toLowerCase(); if (seen.has(k)) return false; seen.add(k); return true; });
}
function groupBy(list, f) {
  const m = new Map();
  for (const x of list) { const k = f(x); if (!m.has(k)) m.set(k, []); m.get(k).push(x); }
  return m;
}

// ---- the platform's fixed category list ----
const slugify = (x) => String(x).replace(/Đ/g, 'd').replace(/đ/g, 'd').normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '');
let PLATFORM = null; // slug-or-name key -> { slug, name, group, order }
async function loadPlatform() {
  if (PLATFORM) return PLATFORM;
  let list;
  try { list = await getJson(`${API}/market/platform-categories`, 1); } catch (e) {
    throw new Error(`Cannot read the platform category list (${e.message}). Build and start the updated MOSA first: deploy\\laptop\\start-demo.ps1 -Build`);
  }
  if (!Array.isArray(list) || list.length === 0) throw new Error('The API returned an empty platform category list.');
  PLATFORM = new Map();
  for (const c of list) { PLATFORM.set(slugify(c.slug), c); PLATFORM.set(slugify(c.name), c); }
  return PLATFORM;
}
const platformFor = (text) => PLATFORM?.get(slugify(text)) ?? null;

// ---- books (Open Library) ----
// [Open Library subject, platform category, topic shown in the description]
const BOOK_SUBJECTS = [
  ['fiction', 'Sách văn học', 'tiểu thuyết'], ['biography', 'Sách văn học', 'tiểu sử và hồi ký'],
  ['business', 'Sách kinh tế & kỹ năng', 'kinh doanh'], ['psychology', 'Sách kinh tế & kỹ năng', 'tâm lý học'],
  ['science', 'Sách khoa học & lịch sử', 'khoa học'], ['history', 'Sách khoa học & lịch sử', 'lịch sử'],
  ['children', 'Sách thiếu nhi', 'thiếu nhi'],
  ['cooking', 'Sách nghệ thuật & đời sống', 'ẩm thực'], ['art', 'Sách nghệ thuật & đời sống', 'nghệ thuật'], ['travel', 'Sách nghệ thuật & đời sống', 'du lịch'],
];
// Open Library's first_publish_year is wrong for many editions (a 1918 novel listed as 1818, 1800 used as a filler), and the
// subject we searched with is not always the book's real subject, so the description names neither: only the author (which
// Open Library does know) and the shelf the book finally sits on.
const BOOK_SHELF = {
  'Sách văn học': 'văn học', 'Sách thiếu nhi': 'sách thiếu nhi', 'Sách kinh tế & kỹ năng': 'kinh tế và kỹ năng',
  'Sách khoa học & lịch sử': 'khoa học và lịch sử', 'Sách nghệ thuật & đời sống': 'nghệ thuật và đời sống',
};
const bookDescription = (authors, shelfName) =>
  `Tác giả: ${authors}. Sách ngoại văn (tiếng Anh)${BOOK_SHELF[shelfName] ? ` thuộc nhóm ${BOOK_SHELF[shelfName]}` : ''}, giấy in đẹp, giao nhanh trong ngày tại nội thành.`;
const BOOK_NONFICTION = new Set(['business', 'psychology', 'science', 'history', 'cooking', 'art', 'travel']);
async function loadBooks() {
  const cands = [];
  for (const [subject, cat, topic] of BOOK_SUBJECTS) {
    // Open Library tags many novels with "business", "science", "history"...: keep fiction out of the non-fiction topics.
    const q = encodeURIComponent(`subject:${subject}${BOOK_NONFICTION.has(subject) ? ' -subject:fiction' : ''}`);
    const base = `${SRC.books}/search.json?q=${q}&fields=key,title,author_name,cover_i,first_publish_year&limit=60`;
    let data;
    try { data = await getJson(base + '&sort=editions', 1); } catch { data = await getJson(base); }
    for (const d of data.docs ?? []) {
      if (!d.cover_i || !d.title || !d.key) continue;
      const olid = String(d.key).split('/').pop().replace(/[^A-Za-z0-9]/g, '');
      if (!olid) continue;
      const pb = roundK(49000 + rnd(olid, 'p', 26) * 8000);
      const hb = roundK(pb * 1.45);
      const authors = (d.author_name ?? []).slice(0, 2).join(', ') || 'Nhiều tác giả';
      const shelf = isChildrensBook(authors, d.title) ? 'Sách thiếu nhi' : (cat === 'Sách thiếu nhi' ? 'Sách văn học' : cat);
      cands.push({
        key: 'bk:' + olid, name: clip(String(d.title), 190), category: shelf, grp: topic,
        description: bookDescription(authors, shelf),
        variants: [
          { sku: `BK-${olid}-PB`, name: 'Bìa mềm', price: pb, compareAt: rnd(olid, 'c', 10) < 3 ? roundK(pb * 1.2) : undefined, weight: 350, stock: 10 + rnd(olid, 's1', 90) },
          { sku: `BK-${olid}-HB`, name: 'Bìa cứng', price: hb, weight: 650, stock: 5 + rnd(olid, 's2', 40) },
        ],
        images: [`${SRC.covers}/b/id/${d.cover_i}-L.jpg`, `${SRC.covers}/b/id/${d.cover_i}-M.jpg`],
      });
    }
    await sleep(400);
  }
  return interleave(groupBy(dedupeByName(cands), (c) => c.grp));
}

// ---- cosmetics and personal care (Open Beauty Facts) ----
// [Open Beauty Facts category, platform category, product type in Vietnamese]
const BEAUTY_TERMS = [
  ['face-creams', 'Mỹ phẩm & làm đẹp', 'kem dưỡng da mặt'], ['lipsticks', 'Mỹ phẩm & làm đẹp', 'son môi'], ['mascaras', 'Mỹ phẩm & làm đẹp', 'mascara'],
  ['foundations', 'Mỹ phẩm & làm đẹp', 'kem nền'], ['nail-polishes', 'Mỹ phẩm & làm đẹp', 'sơn móng tay'], ['sunscreens', 'Mỹ phẩm & làm đẹp', 'kem chống nắng'],
  ['face-masks', 'Mỹ phẩm & làm đẹp', 'mặt nạ'], ['perfumes', 'Nước hoa', 'nước hoa'], ['eaux-de-toilette', 'Nước hoa', 'nước hoa'],
  ['shampoos', 'Sức khỏe & chăm sóc cá nhân', 'dầu gội'], ['shower-gels', 'Sức khỏe & chăm sóc cá nhân', 'sữa tắm'], ['soaps', 'Sức khỏe & chăm sóc cá nhân', 'xà phòng'],
  ['toothpastes', 'Sức khỏe & chăm sóc cá nhân', 'kem đánh răng'], ['deodorants', 'Sức khỏe & chăm sóc cá nhân', 'lăn khử mùi'],
  ['body-lotions', 'Sức khỏe & chăm sóc cá nhân', 'sữa dưỡng thể'], ['hair-conditioners', 'Sức khỏe & chăm sóc cá nhân', 'dầu xả'],
];
async function loadBeauty() {
  const cands = [];
  for (const [term, cat, label] of BEAUTY_TERMS) {
    const url = `${SRC.beauty}/api/v2/search?categories_tags_en=${encodeURIComponent(term)}&sort_by=unique_scans_n&page=1&page_size=100&fields=code,product_name,brands,quantity,image_front_url`;
    let data = { products: [] };
    try { data = await getJson(url); } catch (e) { log(`beauty: ${term} skipped (${e.message})`); }
    if ((data.products?.length ?? 0) < 20) {
      // The category tag may be spelled differently there: fall back to a plain text search for the same words.
      await sleep(SEARCH_PAUSE_MS);
      try {
        data = await getJson(`${SRC.beauty}/cgi/search.pl?search_terms=${encodeURIComponent(term.replace(/-/g, ' '))}&search_simple=1&action=process&json=1&page_size=100&fields=code,product_name,brands,quantity,image_front_url`);
      } catch (e) { log(`beauty: ${term} text search skipped (${e.message})`); }
    }
    for (const p of data.products ?? []) {
      const code = String(p.code ?? '').replace(/[^0-9]/g, '');
      const title = String(p.product_name ?? '').replace(/\s+/g, ' ').trim();
      if (code.length < 6 || title.length < 3 || !/\p{L}/u.test(title) || !p.image_front_url) continue;
      const brand = String(p.brands ?? '').split(',')[0].trim();
      const name = clip(brand && !title.toLowerCase().includes(brand.toLowerCase()) ? `${brand} ${title}` : title, 190);
      const price = roundK(59000 + rnd(code, 'p', 40) * 12000);
      const size = String(p.quantity ?? '').trim();
      cands.push({
        key: 'bt:' + code, name, category: cat, grp: term,
        description: `${label.charAt(0).toUpperCase() + label.slice(1)}${brand ? ' của thương hiệu ' + brand : ''}${size ? ', quy cách ' + size : ''}. Thông tin sản phẩm lấy từ Open Beauty Facts (cơ sở dữ liệu mở về mỹ phẩm và chăm sóc cá nhân). Giao toàn quốc.`,
        variants: [{ sku: `BT-${code}`, name: size ? clip(size, 60) : 'Tiêu chuẩn', price, compareAt: rnd(code, 'c', 10) < 3 ? roundK(price * 1.2) : undefined, weight: 150 + rnd(code, 'w', 400), stock: 15 + rnd(code, 's', 120) }],
        images: [String(p.image_front_url)],
      });
    }
    await sleep(SEARCH_PAUSE_MS);
  }
  return interleave(groupBy(dedupeByName(cands), (c) => c.grp));
}

// ---- art prints and home decoration (Cleveland Museum of Art Open Access, CC0) ----
// The Art Institute of Chicago API sits behind Cloudflare and answers 403 to many home connections, so this store uses the
// Cleveland Museum of Art open-access API instead: one call returns the artwork, its credit line and a ready image URL.
// [search words (or '' for none), CMA object type, platform category, product type]
const ART_QUERIES = [
  ['landscape', 'Painting', 'Tranh & poster', 'tranh phong cảnh'], ['portrait', 'Painting', 'Tranh & poster', 'tranh chân dung'],
  ['flowers', 'Painting', 'Tranh & poster', 'tranh hoa'], ['still life', 'Painting', 'Tranh & poster', 'tranh tĩnh vật'],
  ['ships sea', 'Painting', 'Tranh & poster', 'tranh biển và thuyền'], ['japan', 'Print', 'Tranh & poster', 'tranh khắc gỗ Nhật'],
  ['city street', 'Print', 'Tranh & poster', 'tranh phố thị'], ['horse', 'Print', 'Tranh & poster', 'tranh động vật'],
  ['birds', 'Print', 'Tranh & poster', 'tranh chim muông'],
  ['vase', 'Ceramic', 'Nội thất & trang trí', 'bình trang trí'], ['bowl', 'Ceramic', 'Nội thất & trang trí', 'bát đĩa trang trí'],
  ['figure', 'Sculpture', 'Nội thất & trang trí', 'tượng trang trí'], ['', 'Textile', 'Nội thất & trang trí', 'thảm treo tường'],
];
async function loadArt() {
  const cands = [];
  for (const [words, type, cat, label] of ART_QUERIES) {
    const url = `${SRC.art}/artworks/?${words ? 'q=' + encodeURIComponent(words) + '&' : ''}type=${encodeURIComponent(type)}&has_image=1&cc0=1&limit=60&skip=0&fields=id,title,creation_date,type,images,creators,share_license_status`;
    let data;
    try { data = await getJson(url); } catch (e) { log(`art: "${words || type}" skipped (${e.message})`); continue; }
    const decor = cat !== 'Tranh & poster';
    for (const a of data.data ?? []) {
      const web = a.images?.web?.url;
      if (!a.id || !a.title || !web || (a.share_license_status && a.share_license_status !== 'CC0')) continue;
      const id = String(a.id);
      const artist = String(a.creators?.[0]?.description ?? '').split('\n')[0].replace(/\s*\(.*$/, '').trim();
      const title = String(a.title).replace(/\s+/g, ' ').trim();
      const name = clip(artist && !/^anonymous|^unknown/i.test(artist) ? `${title} – ${artist}` : title, 190);
      const when = String(a.creation_date ?? '').trim();
      const base = 189000 + rnd(id, 'p', 20) * 10000;
      const sizes = decor
        ? [['Cỡ nhỏ', 1, 600], ['Cỡ lớn', 1.9, 1500]]
        : [['Khổ 30×40 cm', 1, 250], ['Khổ 50×70 cm', 1.9, 450], ['Khổ 70×100 cm', 3.2, 800]];
      cands.push({
        key: 'ar:' + id, name, category: cat, grp: `${type}:${words}`,
        description: decor
          ? `Vật phẩm trang trí (${label}) phỏng theo hiện vật "${title}"${artist ? ' của ' + artist : ''}${when ? ', ' + when : ''}. Hình ảnh và dữ liệu gốc thuộc bộ sưu tập mở của Cleveland Museum of Art (CC0). Giao toàn quốc.`
          : `Tranh in giclée chất lượng cao (${label}) phỏng theo tác phẩm "${title}"${artist ? ' của ' + artist : ''}${when ? ', ' + when : ''}. Hình ảnh và dữ liệu gốc thuộc bộ sưu tập mở của Cleveland Museum of Art (CC0, phạm vi công cộng). In trên giấy mỹ thuật, giao toàn quốc.`,
        variants: sizes.map(([vn, mult, w], i) => ({
          sku: `AR-${id}-${i + 1}`, name: vn, price: roundK(base * mult), compareAt: i === 0 && rnd(id, 'c', 10) < 3 ? roundK(base * 1.2) : undefined, weight: w, stock: 8 + rnd(id, 's' + i, 60),
        })),
        images: [web, a.images?.print?.url].filter(Boolean),
      });
    }
    await sleep(500);
  }
  return interleave(groupBy(dedupeByName(cands), (c) => c.grp));
}

// ---- general merchandise (DummyJSON) ----
const DJ_CAT = {
  smartphones: 'Điện thoại', tablets: 'Máy tính bảng', laptops: 'Laptop', 'mobile-accessories': 'Phụ kiện điện thoại',
  'kitchen-accessories': 'Dụng cụ nhà bếp', 'home-decoration': 'Nội thất & trang trí', furniture: 'Nội thất & trang trí', lighting: 'Nội thất & trang trí',
  beauty: 'Mỹ phẩm & làm đẹp', 'skin-care': 'Mỹ phẩm & làm đẹp', fragrances: 'Nước hoa',
  'mens-shirts': 'Áo nam', tops: 'Áo nữ', 'womens-dresses': 'Váy đầm', 'mens-shoes': 'Giày dép', 'womens-shoes': 'Giày dép',
  'womens-bags': 'Túi xách & ví', 'mens-watches': 'Đồng hồ', 'womens-watches': 'Đồng hồ', sunglasses: 'Kính mắt', 'womens-jewellery': 'Trang sức',
  'sports-accessories': 'Thể thao & dã ngoại', automotive: 'Xe cộ & phụ tùng', vehicle: 'Xe cộ & phụ tùng', motorcycle: 'Xe cộ & phụ tùng',
  // "groceries" is food: it has no platform category, so those products are left out.
};
async function loadGeneral() {
  const data = await getJson(`${SRC.dummyjson}/products?limit=0`);
  const all = [];
  for (const p of data.products ?? []) {
    const url = p.images?.[0] ?? p.thumbnail;
    if (!p.title || !url) continue;
    const price = roundK((Number(p.price) || 10) * 25000);
    const disc = Number(p.discountPercentage) || 0;
    const compareAt = disc >= 5 && disc < 90 ? roundK(price / (1 - disc / 100)) : undefined;
    all.push({
      key: 'dj:' + p.id, name: clip(String(p.title), 190), category: DJ_CAT[p.category] ?? '', raw: p.category,
      description: `${p.brand ? 'Thương hiệu ' + p.brand + '. ' : ''}${clip(String(p.description ?? ''), 600)} (Mô tả gốc của nhà cung cấp, bằng tiếng Anh.) Bảo hành theo chính sách cửa hàng, giao toàn quốc.`,
      variants: [{ sku: `DJ-${p.id}`, name: 'Mặc định', price, compareAt: compareAt && compareAt > price ? compareAt : undefined, weight: Math.min(5000, Math.max(50, Math.round((Number(p.weight) || 1) * 100))), stock: Math.min(200, Math.max(5, Number(p.stock) || 20)) }],
      images: [...new Set([p.images?.[0], p.thumbnail].filter(Boolean))],
    });
  }
  const skip = new Set(['vehicle', 'motorcycle']);
  const main = interleave(groupBy(all.filter((c) => c.category && !skip.has(c.raw)), (c) => c.category));
  const extra = all.filter((c) => c.category && skip.has(c.raw));
  return [...main, ...extra];
}

// ------------------------------------------------------------------ API client
let gateAt = 0;
async function gate() {
  const now = Date.now();
  const at = Math.max(now, gateAt);
  gateAt = at + GAP_MS;
  if (at > now) await sleep(at - now);
}

async function call(sess, method, route, { json, form } = {}) {
  for (let attempt = 0; ; attempt++) {
    await gate();
    const headers = {};
    if (sess?.access) headers.Authorization = 'Bearer ' + sess.access;
    let body;
    if (json !== undefined) { headers['Content-Type'] = 'application/json'; body = JSON.stringify(json); } else if (form) body = form;
    let res;
    try { res = await fetch(API + route, { method, headers, body, signal: AbortSignal.timeout(60000) }); } catch (e) {
      if (attempt < 3) { await sleep(2000 * (attempt + 1)); continue; }
      throw new Error(`${method} ${route}: ${e.message}. Is the API running (start-demo.ps1)?`);
    }
    if (res.status === 401 && sess?.relogin && attempt < 3) { await sess.relogin(); continue; }
    if (res.status === 429) {
      const wait = Number(res.headers.get('retry-after')) || 20;
      log(`Rate limit reached, waiting ${wait}s`);
      await sleep(wait * 1000);
      continue;
    }
    if (res.status >= 500 && attempt < 2) { await sleep(2000 * (attempt + 1)); continue; }
    const text = await res.text();
    let data = null;
    try { data = text ? JSON.parse(text) : null; } catch { /* not JSON */ }
    if (!res.ok) {
      const err = new Error(`${method} ${route} -> ${res.status} ${text.slice(0, 300)}`);
      err.status = res.status; err.data = data;
      throw err;
    }
    return data;
  }
}

async function openSession(email, password, portal) {
  const sess = { email, access: null, tenant: null, _p: null };
  sess.login = async () => {
    let r = await call(null, 'POST', '/auth/login', { json: { email, password, portal } });
    if (r.needsTenantSelection && r.tenants?.length) r = await call(null, 'POST', '/auth/login', { json: { email, password, portal, tenantId: r.tenants[0].id } });
    if (!r.accessToken) throw new Error('Login for ' + email + ' returned no access token');
    sess.access = r.accessToken;
    sess.tenant = r.tenant ?? null;
  };
  sess.relogin = () => (sess._p ??= sess.login().finally(() => { sess._p = null; }));
  await sess.login();
  return sess;
}

// ------------------------------------------------------------------ steps
async function ensureStore(s) {
  try {
    await call(null, 'POST', '/business/register', {
      json: { token: s.token, password: OWNER_PASSWORD, phone: s.phone, businessType: 'enterprise', legalName: s.legal, brandName: s.brand, taxCode: s.tax, slug: s.slug },
    });
    log(`Opened store ${s.slug}`);
  } catch (e) {
    if (e.status !== 400 && e.status !== 409) throw e;
    log(`${s.slug}: registration skipped (${e.status}); trying to sign in`);
    try { await openSession(s.email, OWNER_PASSWORD, 'business'); } catch {
      throw new Error(`${s.slug}: cannot register (${e.message}) and cannot sign in. Run "invites" again, or check the store does not exist with another owner.`);
    }
  }
  return openSession(s.email, OWNER_PASSWORD, 'business');
}

async function ensurePro(s, owner, admin) {
  let b = await call(owner, 'GET', '/billing');
  if (b.subscription?.planCode === 'pro') { log(`${s.slug}: already on Pro`); return; }
  if (!(b.invoices ?? []).some((i) => i.status === 'Open')) b = await call(owner, 'POST', '/billing/change-plan', { json: { planCode: 'pro' } });
  const open = await call(admin, 'GET', '/admin/invoices?status=open');
  const inv = (open ?? []).find((i) => i.tenantId === owner.tenant?.id) ?? (open ?? []).find((i) => i.storeName === s.brand);
  if (!inv) throw new Error(`${s.slug}: no open invoice to mark paid`);
  await call(admin, 'POST', `/admin/invoices/${inv.id}/mark-paid`);
  b = await call(owner, 'GET', '/billing');
  log(`${s.slug}: plan is now ${b.subscription?.planCode ?? '?'} (products allowed: ${b.quotas?.products ?? '?'})`);
}

function loadProgress(s) {
  const f = path.join(OUT, `progress-${s.slug}.json`);
  try { return JSON.parse(readFileSync(f, 'utf8')); } catch { return { created: {} }; }
}
function saveProgress(s, p) { writeFileSync(path.join(OUT, `progress-${s.slug}.json`), JSON.stringify(p)); }

async function fillStore(s, owner) {
  await loadPlatform();
  log(`${s.slug}: reading the data source...`);
  const all = await s.load();
  // The category list is fixed for the whole platform: a candidate outside it would never be shown, so it is not created at all.
  const seenKeys = new Set();
  const cands = all.filter((c) => platformFor(c.category) && !seenKeys.has(c.key) && seenKeys.add(c.key)); // one candidate per source id
  const dropped = [...new Set(all.filter((c) => !platformFor(c.category)).map((c) => c.category || '(none)'))];
  if (dropped.length) log(`${s.slug}: ${all.length - cands.length} candidates left out, category not on the platform list: ${dropped.join(', ')}`);
  log(`${s.slug}: ${cands.length} candidates, target ${PER_STORE} products with a photo`);
  const prog = loadProgress(s);
  const catIds = new Map(); // platform slug -> the store's own category id
  for (const c of (await call(owner, 'GET', '/catalog/categories')) ?? []) catIds.set(c.slug, c.id);
  const catPending = new Map();
  const categoryId = (plat) => {
    if (catIds.has(plat.slug)) return Promise.resolve(catIds.get(plat.slug));
    if (!catPending.has(plat.slug)) {
      catPending.set(plat.slug, call(owner, 'POST', '/catalog/categories', { json: { name: plat.name, sortOrder: plat.order } })
        .then((c) => { catIds.set(plat.slug, c.id); return c.id; })
        .catch(async (e) => {
          if (e.status !== 409) throw e;
          const again = ((await call(owner, 'GET', '/catalog/categories')) ?? []).find((c) => c.slug === plat.slug);
          if (!again) throw e;
          catIds.set(plat.slug, again.id);
          return again.id;
        }));
    }
    return catPending.get(plat.slug);
  };

  let done = Object.values(prog.created).filter((x) => x.imaged).length;
  let failed = 0;
  let next = 0;
  const started = Date.now();
  let finished = 0;

  async function finishProduct(c, rec) {
    if (!rec.stocked) {
      for (const v of c.variants) {
        const vid = rec.variants?.[v.sku];
        if (vid) await call(owner, 'POST', '/inventory/adjust', { json: { variantId: vid, delta: v.stock, note: 'Nhập kho ban đầu' } });
      }
      rec.stocked = true; saveProgress(s, prog);
    }
  }

  async function worker() {
    for (;;) {
      if (done >= PER_STORE) return;
      const c = cands[next++];
      if (!c) return;
      const known = prog.created[c.key];
      if (known?.imaged) continue;

      let img = null;
      if (!known) {
        img = await fetchImage(c.images); // photo first: a product is only created when its photo is available
        if (!img) { failed++; continue; }
      }
      if (done >= PER_STORE) return;
      done++; // reserve a slot for this product
      try {
        let rec = known;
        if (!rec) {
          const catId = await categoryId(platformFor(c.category));
          let p;
          try {
            p = await call(owner, 'POST', '/catalog/products', {
              json: {
                name: c.name, description: c.description, categoryId: catId, status: 'active',
                variants: c.variants.map((v) => ({ sku: v.sku, name: v.name, priceVnd: v.price, compareAtPriceVnd: v.compareAt, weightGrams: v.weight })),
              },
            });
          } catch (e) {
            if (e.status === 409) { done--; failed++; log(`${s.slug}: ${c.key} already exists or its name is taken, skipped`); continue; }
            throw e;
          }
          rec = { id: p.id, stocked: false, imaged: false, variants: Object.fromEntries((p.variants ?? []).map((v) => [v.sku, v.id])) };
          prog.created[c.key] = rec; saveProgress(s, prog);
        }
        await finishProduct(c, rec);
        if (!rec.imaged) {
          const use = img ?? (await fetchImage(c.images));
          if (!use) throw new Error('photo could not be downloaded');
          const form = new FormData();
          form.append('file', new Blob([use.buf], { type: use.type }), 'photo' + use.ext);
          await call(owner, 'POST', `/catalog/products/${rec.id}/images`, { form });
          rec.imaged = true; saveProgress(s, prog);
        }
        finished++;
        if (finished % 10 === 0) {
          const rate = finished / Math.max(0.05, (Date.now() - started) / 60000);
          const have = Object.values(prog.created).filter((x) => x.imaged).length;
          log(`${s.slug}: ${have}/${PER_STORE} products (about ${Math.max(0, Math.round((PER_STORE - have) / Math.max(rate, 0.1)))} min left)`);
        }
      } catch (e) {
        done--; failed++;
        log(`${s.slug}: ${c.key} failed: ${e.message}`);
      }
    }
  }

  await Promise.all([worker(), worker(), worker()]);
  log(`${s.slug}: finished with ${done} products (${failed} candidates skipped)`);
  return done;
}

async function verify(s) {
  try {
    const r = await call(null, 'GET', `/store/${s.slug}/products?pageSize=1`);
    log(`${s.slug}: storefront reports ${r?.total ?? '?'} products`);
  } catch (e) { log(`${s.slug}: storefront check skipped (${e.message})`); }
}

// ------------------------------------------------------------------ commands
function invitesSql() {
  // Column names are snake_case in the database (see EcomDbContext).
  const out = ['SET NOCOUNT ON;', '-- One-time registration links for the demo stores (valid 48 hours). Run on the MOSA database.'];
  for (const s of selected()) {
    const h = sha256(s.token);
    out.push(
      `IF EXISTS (SELECT 1 FROM dbo.registration_invites WHERE token_hash = '${h}')`,
      `  UPDATE dbo.registration_invites SET used_at = NULL, expires_at = DATEADD(hour, 48, SYSUTCDATETIME()) WHERE token_hash = '${h}';`,
      'ELSE',
      `  INSERT INTO dbo.registration_invites (id, email, token_hash, expires_at, used_at, created_at) VALUES (NEWID(), N'${s.email}', '${h}', DATEADD(hour, 48, SYSUTCDATETIME()), NULL, SYSUTCDATETIME());`,
    );
  }
  out.push("SELECT email, expires_at, used_at FROM dbo.registration_invites WHERE email LIKE N'%@seed.mosa.local';");
  return out.join('\n') + '\n';
}

/** Runs a SQL file with sqlcmd (Windows sign-in); when that is not possible, tells the user how to run it in SSMS. */
function runSqlFile(file, next) {
  const server = demoEnv.DB_SERVER, db = demoEnv.DB_NAME;
  if (server && db) {
    for (const extra of [['-C'], []]) {
      try {
        const out = execFileSync('sqlcmd', ['-S', server, '-d', db, '-E', ...extra, '-b', '-i', file], { encoding: 'utf8' });
        console.log(out);
        log(`Done in [${db}] on ${server}. ${next}`);
        return true;
      } catch (e) {
        if (e.code === 'ENOENT') break;
        const detail = String(e.stdout || e.stderr || e.message).trim().split(/\r?\n/).slice(0, 3).join(' | ');
        if (!extra.length) log('sqlcmd said: ' + detail);
      }
    }
  }
  log('Could not run sqlcmd. Open this file in SSMS, select the database used by MOSA, and run it:');
  log('  ' + file);
  log(next);
  return false;
}

function runInvites() {
  const file = path.join(OUT, 'invites.sql');
  writeFileSync(file, invitesSql());
  runSqlFile(file, 'Next: node tools/seed/seed-marketplace.mjs run');
}

// Categories made before the platform list existed (or by hand while testing) that clearly mean one of the platform categories.
const LEGACY_TO_PLATFORM = {
  'tieu-thuyet': 'sach-van-hoc', 'tieu-su-va-hoi-ky': 'sach-van-hoc',
  'kinh-doanh': 'sach-kinh-te-ky-nang', 'tam-ly-hoc': 'sach-kinh-te-ky-nang',
  'khoa-hoc': 'sach-khoa-hoc-lich-su', 'lich-su': 'sach-khoa-hoc-lich-su',
  'am-thuc': 'sach-nghe-thuat-doi-song', 'nghe-thuat': 'sach-nghe-thuat-doi-song', 'du-lich': 'sach-nghe-thuat-doi-song',
  'noi-that-trang-tri': 'noi-that-va-trang-tri', 'dong-ho-trang-suc': 'dong-ho', 'ao-thun': 'ao-nam', 'hoa-qua-tang': 'qua-tang',
  'sach-van-phong-pham': 'van-phong-pham',
};

const sqlStr = (x) => "N'" + String(x).replace(/'/g, "''") + "'";

function recategorizeSql(list) {
  const out = [
    'SET NOCOUNT ON;',
    "EXEC sp_set_session_context N'bypass_rls', N'on';",
    '-- Moves categories made before the fixed platform list into it, and sets the platform names. Products are never deleted.',
    'DECLARE @platform TABLE (slug nvarchar(100) PRIMARY KEY, name nvarchar(200) NOT NULL, sort_order int NOT NULL);',
    'DECLARE @map TABLE (old_slug nvarchar(100) PRIMARY KEY, new_slug nvarchar(100) NOT NULL);',
    ...list.map((c) => `INSERT @platform VALUES (${sqlStr(c.slug)}, ${sqlStr(c.name)}, ${Number(c.order) || 0});`),
    ...Object.entries(LEGACY_TO_PLATFORM).map(([o, n]) => `INSERT @map VALUES (${sqlStr(o)}, ${sqlStr(n)});`),
    'DECLARE @id uniqueidentifier, @tenant uniqueidentifier, @new nvarchar(100), @target uniqueidentifier;',
    'SET XACT_ABORT ON;',
    'BEGIN TRANSACTION;',
    'DECLARE cur CURSOR LOCAL FORWARD_ONLY STATIC READ_ONLY FOR',
    '  SELECT c.id, c.tenant_id, m.new_slug FROM dbo.categories c JOIN @map m ON m.old_slug = c.slug;',
    'OPEN cur;',
    'FETCH NEXT FROM cur INTO @id, @tenant, @new;',
    'WHILE @@FETCH_STATUS = 0',
    'BEGIN',
    '  SET @target = (SELECT TOP 1 id FROM dbo.categories WHERE tenant_id = @tenant AND slug = @new AND id <> @id);',
    '  IF @target IS NULL',
    '    UPDATE dbo.categories SET slug = @new WHERE id = @id;',
    '  ELSE',
    '  BEGIN',
    '    UPDATE dbo.products SET category_id = @target WHERE category_id = @id;',
    '    UPDATE dbo.categories SET parent_id = @target WHERE parent_id = @id;',
    '    DELETE FROM dbo.categories WHERE id = @id;',
    '  END',
    '  FETCH NEXT FROM cur INTO @id, @tenant, @new;',
    'END',
    'CLOSE cur; DEALLOCATE cur;',
    'UPDATE c SET c.name = p.name, c.sort_order = p.sort_order, c.is_active = 1 FROM dbo.categories c JOIN @platform p ON p.slug = c.slug;',
    'COMMIT TRANSACTION;',
    '-- Result: for every store, how many products the marketplace can list.',
    'SELECT t.slug AS store, COUNT(*) AS products, SUM(CASE WHEN pl.slug IS NOT NULL THEN 1 ELSE 0 END) AS listed_on_marketplace',
    'FROM dbo.products p JOIN dbo.tenants t ON t.id = p.tenant_id',
    'LEFT JOIN dbo.categories c ON c.id = p.category_id AND c.is_active = 1',
    'LEFT JOIN @platform pl ON pl.slug = c.slug',
    'GROUP BY t.slug ORDER BY t.slug;',
  ];
  return out.join('\n') + '\n';
}

async function runRecategorize() {
  await loadPlatform();
  const list = [...new Map([...PLATFORM.values()].map((c) => [c.slug, c])).values()];
  const file = path.join(OUT, 'recategorize.sql');
  // UTF-16 with a byte-order mark: sqlcmd and SSMS read Vietnamese letters correctly from it.
  writeFileSync(file, Buffer.concat([Buffer.from([0xff, 0xfe]), Buffer.from(recategorizeSql(list), 'utf16le')]));
  log(`${list.length} platform categories. This changes category names and merges old categories; products are kept. Back up first: deploy\\laptop\\snapshot.ps1 -Save`);
  runSqlFile(file, 'Reload the MOSA home page: only products in platform categories are listed.');
}

// ---- repair the categories of the books that are already in the store ----
// Scores the subjects Open Library lists for a book against the five book categories. null = no clear match (the book is left alone).
const BOOK_RULES = [
  ['Sách thiếu nhi', /juvenile|children|picture book|fairy tale/],
  ['Sách văn học', /\bfiction\b|novel|short stories|poetry|poems|\bdrama\b|\bplays\b|romance|mystery|fantasy|literature|biograph|memoir|satire|humou?r|adventure|ghost|horror/],
  ['Sách kinh tế & kỹ năng', /business|econom|management|financ|invest|money|marketing|psycholog|self-help|success|leadership|career|accounting|labou?r|\blaw\b|industr|trade|motivation/],
  ['Sách khoa học & lịch sử', /science|history|physics|biolog|chemistry|mathematic|philosoph|religio|politic|\bwar\b|natural|astronom|technolog|engineering|geograph|anthropolog|sociolog|ethics|medicine/],
  ['Sách nghệ thuật & đời sống', /\bart\b|\barts\b|painting|music|photograph|architecture|design|cooking|cookery|recipe|\bfood\b|travel|gardening|household|handicraft|sports|decorat|fashion|etiquette|dance/],
];
// Open Library gives almost every classic dozens of subject tags, including "Juvenile literature" or "Children's plays" for Hamlet,
// Dracula or Oliver Twist (they come from school and abridged editions). A juvenile tag therefore says nothing about the book, and the
// children's shelf is decided by the author (and, for authors who also wrote for adults, the title).
const KIDS_BY_AUTHOR = [
  [/\bbaum\b/i], [/\bmontgomery\b.*\blucy|\blucy maud\b/i], [/\blewis carroll\b/i], [/\bkenneth grahame\b/i], [/\bj\.? ?m\.? barrie\b/i],
  [/\bfrances hodgson burnett\b/i], [/\bjohanna spyri\b/i], [/\blouisa may alcott\b/i], [/\bbeatrix potter\b/i], [/\ba\.? ?a\.? milne\b/i],
  [/\be\.? ?b\.? white\b/i], [/\broald dahl\b/i], [/\bseuss\b/i], [/\bandersen\b/i], [/\bgrimm\b/i], [/\bperrault\b/i], [/\baesop\b/i],
  [/\bcollodi\b/i], [/\bnesbit\b/i], [/\bgeorge macdonald\b/i, /north wind|princess|goblin|curdie|golden key|wise woman|giant'?s heart/i],
  [/\bkipling\b/i, /jungle book|just so|puck of/i], [/\bstevenson\b/i, /child'?s garden/i],
];
const KIDS_BY_TITLE = /\b(children'?s|child'?s|fairy tales?|nursery|picture book|bedtime)\b/i;
const isChildrensBook = (authors, title) =>
  KIDS_BY_TITLE.test(title ?? '') || KIDS_BY_AUTHOR.some(([a, t]) => a.test(authors ?? '') && (!t || t.test(title ?? '')));

function bookCategoryFromSubjects(subjects) {
  const list = (subjects ?? []).map((x) => String(x).toLowerCase().replace(/non-?fiction/g, '')).slice(0, 40);
  const score = BOOK_RULES.map(([, re]) => list.filter((x) => re.test(x)).length);
  // (index 0, the children's shelf, is decided by isChildrensBook, never by tags)
  let best = -1, bi = 1;
  for (let i = 1; i < score.length; i++) if (score[i] > best) { best = score[i]; bi = i; }
  return best > 0 ? BOOK_RULES[bi][0] : null;
}

async function runFixBooks() {
  await loadPlatform();
  const s = STORES.find((x) => x.key === 'books');
  const owner = await openSession(s.email, OWNER_PASSWORD, 'business');
  const prog = loadProgress(s);
  const entries = Object.entries(prog.created).filter(([k, r]) => k.startsWith('bk:') && r?.id);
  if (!entries.length) throw new Error(`No books found in tools/seed/out/progress-${s.slug}.json. Run this on the laptop that seeded the store.`);
  const catIds = new Map();
  for (const c of (await call(owner, 'GET', '/catalog/categories')) ?? []) catIds.set(c.slug, c.id);
  const idFor = async (plat) => {
    if (!catIds.has(plat.slug)) catIds.set(plat.slug, (await call(owner, 'POST', '/catalog/categories', { json: { name: plat.name, sortOrder: plat.order } })).id);
    return catIds.get(plat.slug);
  };
  const dry = process.argv.includes('--dry');
  const tally = new Map(), kidsShelf = [];
  let unknown = 0, failed = 0;
  log(`${s.slug}: sorting ${entries.length} books${dry ? ' (dry run: nothing is changed)' : ''}...`);
  for (const [key, rec] of entries) {
    const olid = key.slice(3);
    try {
      const cur = await call(owner, 'GET', `/catalog/products/${rec.id}`);
      // The author comes from the current description; the year and topic words in it are dropped (see bookDescription).
      const m = /^Tác giả: (.*?)\. (?:Xuất bản lần đầu năm \d+\. )?Sách ngoại văn/s.exec(cur?.description ?? '');
      const authors = m?.[1] ?? '';
      let cat = isChildrensBook(authors, cur?.name) ? 'Sách thiếu nhi' : null;
      if (!cat) {
        let work = null;
        try { work = await getJson(`${SRC.books}/works/${olid}.json`, 2); } catch { failed++; }
        cat = work ? bookCategoryFromSubjects(work.subjects) : null;
      }
      if (!cat) { unknown++; cat = 'Sách văn học'; } // no usable subject: most of these classics are novels, and never leave one on the children's shelf by accident
      if (cat === 'Sách thiếu nhi') kidsShelf.push(`${cur?.name} (${authors})`);
      const body = {};
      if (cat) body.categoryId = await idFor(platformFor(cat));
      if (m) body.description = bookDescription(authors, cat);
      if (!dry && Object.keys(body).length) await call(owner, 'PATCH', `/catalog/products/${rec.id}`, { json: body });
      if (cat) tally.set(cat, (tally.get(cat) ?? 0) + 1);
    } catch (e) { failed++; log(`${s.slug}: ${key} not updated: ${e.message}`); }
    await sleep(250);
  }
  log(`${s.slug}: children's shelf: ${kidsShelf.join('; ') || '(none)'}`);
  log(`${s.slug}: books by category now: ${[...tally].map(([c, n]) => `${c} ${n}`).join(', ') || '(none moved)'}; no clear subject: ${unknown}; errors: ${failed}`);
}

const RETIRE = ['bep-nha-xanh', 'quay-bar-dem'];
async function runRetire() {
  const admin = await openSession(ADMIN_EMAIL, ADMIN_PASSWORD, 'platform');
  for (const slug of RETIRE) {
    const rows = (await call(admin, 'GET', '/admin/tenants?q=' + encodeURIComponent(slug))) ?? [];
    const t = rows.find((r) => r.slug === slug);
    if (!t) { log(`${slug}: store not found, nothing to do`); continue; }
    if (String(t.status).toLowerCase() === 'suspended') { log(`${slug}: already suspended`); continue; }
    await call(admin, 'POST', `/admin/tenants/${t.id}/suspend`, { json: { reason: 'Danh mục đồ ăn, đồ uống không phù hợp bán hàng online trên nền tảng' } });
    log(`${slug}: suspended (reversible, nothing deleted)`);
  }
}

async function runAll() {
  const [major] = process.versions.node.split('.').map(Number);
  if (major < 18) throw new Error('Node 18 or newer is required (found ' + process.versions.node + ')');
  const t0 = Date.now();
  await loadPlatform();
  log(`Platform categories: ${new Set([...PLATFORM.values()].map((c) => c.slug)).size}`);
  const stores = selected();
  const admin = await openSession(ADMIN_EMAIL, ADMIN_PASSWORD, 'platform');
  const owners = new Map();
  for (const s of stores) {
    const owner = await ensureStore(s);
    owners.set(s.slug, owner);
    await ensurePro(s, owner, admin);
  }
  const accounts = [];
  for (const s of stores) {
    await fillStore(s, owners.get(s.slug));
    await verify(s);
    accounts.push(`${s.brand}\n  shop:  http://localhost:3000/s/${s.slug}\n  owner: ${s.email}\n  password: ${OWNER_PASSWORD}\n`);
    writeFileSync(path.join(OUT, 'seed-accounts.txt'), accounts.join('\n'));
  }
  log(`Done in ${Math.round((Date.now() - t0) / 60000)} minutes. Owner accounts: tools/seed/out/seed-accounts.txt`);
}

try {
  if (cmd === 'invites') runInvites();
  else if (cmd === 'run') await runAll();
  else if (cmd === 'recategorize') await runRecategorize();
  else if (cmd === 'retire') await runRetire();
  else if (cmd === 'fixbooks') await runFixBooks();
  else console.log('Usage: node tools/seed/seed-marketplace.mjs invites | run | recategorize | retire | fixbooks   (see the header of this file)');
} catch (e) {
  console.error('ERROR: ' + (e?.message ?? e));
  process.exit(1);
}
