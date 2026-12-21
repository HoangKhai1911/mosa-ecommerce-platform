"use client";
import Link from "next/link";
import { useEffect, useMemo, useRef, useState, type FormEvent } from "react";
import { API_URL, del, get, getTokens, pub, qs, upload, type Scope } from "@/lib/api";
import { compactCount, dt, reviewMediaUrl } from "@/lib/format";
import { useLoad } from "@/lib/hooks";
import { useLanguage } from "@/lib/i18n";
import { getCurrentLanguage } from "@/lib/locale";
import type { MyReviewState, Review, ReviewList, ReviewMedia, StoreProfile } from "@/lib/types";
import { Empty, ErrorText, Loading, Pager } from "@/components/ui";

export const MAX_PHOTOS = 6;
export const MAX_VIDEO_SECONDS = 15;
const MAX_PHOTO_BYTES = 3 * 1024 * 1024;
const MAX_VIDEO_BYTES = 25 * 1024 * 1024;

/** Stars filled to a fraction (4.5 shows four and a half). Read-only. */
export function Stars({ value, size = 16, label }: { value: number; size?: number; label?: string }) {
  const pct = Math.max(0, Math.min(5, value)) * 20;
  return (
    <span className="rv-stars" style={{ fontSize: size }} role="img" aria-label={label ?? `${value.toFixed(1)} / 5`}>
      <span className="rv-stars-bg" aria-hidden>★★★★★</span>
      <span className="rv-stars-fg" aria-hidden style={{ width: `${pct}%` }}>★★★★★</span>
    </span>
  );
}

/** "★ 4.5 (12)" for a product card. Renders nothing when nobody has reviewed the product yet. */
export function RatingLine({ rating, count }: { rating?: number; count?: number }) {
  if (!count || !rating) return null;
  return <span className="rv-line"><Stars value={rating} size={13} /><b>{rating.toFixed(1)}</b><span className="muted">({count})</span></span>;
}

/** Who sells here: brand, registered business name and how many orders the store has delivered. */
export function SellerFacts({ profile, slug, link = false }: { profile: StoreProfile; slug: string; link?: boolean }) {
  const { t } = useLanguage();
  const title = profile.brand || profile.name;
  return (
    <div className="seller-box">
      <div className="seller-main">
        <span className="seller-avatar" aria-hidden>{title.charAt(0).toUpperCase()}</span>
        <div className="seller-names">
          <strong>{link ? <Link href={`/s/${slug}`}>{title}</Link> : title}</strong>
          {profile.brand && profile.brand !== profile.name && <span className="muted small">{profile.name}</span>}
          {profile.legalName && <span className="muted small">{t("Business")}: {profile.legalName}</span>}
        </div>
      </div>
      <div className="seller-stats">
        <span><b>{compactCount(profile.ordersSold)}</b> {t("orders delivered")}</span>
        {profile.reviewCount > 0 && <span><b>{profile.rating.toFixed(1)}</b> ★ <span className="muted">({profile.reviewCount})</span></span>}
      </div>
    </div>
  );
}

function PlayBadge() { return <span className="rv-play" aria-hidden>▶</span>; }

/** A photo or video of a review, as a small thumbnail that opens a larger view. */
function MediaThumb({ store, media, onOpen, label }: { store: string; media: ReviewMedia; onOpen: () => void; label: string }) {
  const src = reviewMediaUrl(store, media.id);
  return (
    <button type="button" className="rv-thumb" onClick={onOpen} aria-label={label}>
      {media.kind === "video"
        ? <><video src={`${src}#t=0.1`} preload="metadata" muted playsInline /><PlayBadge /></>
        // eslint-disable-next-line @next/next/no-img-element
        : <img src={src} alt="" loading="lazy" />}
    </button>
  );
}

/** Full-size view of one photo or video. Esc, a click outside or the close button closes it. */
function Lightbox({ items, start, onClose, srcOf }: { items: ReviewMedia[]; start: number; onClose: () => void; srcOf: (m: ReviewMedia) => string }) {
  const { t } = useLanguage();
  const [i, setI] = useState(start);
  const closeRef = useRef<HTMLButtonElement>(null);
  useEffect(() => {
    closeRef.current?.focus();
    const key = (e: KeyboardEvent) => {
      if (e.key === "Escape") onClose();
      else if (e.key === "ArrowRight") setI((n) => Math.min(items.length - 1, n + 1));
      else if (e.key === "ArrowLeft") setI((n) => Math.max(0, n - 1));
    };
    window.addEventListener("keydown", key);
    const prev = document.body.style.overflow;
    document.body.style.overflow = "hidden";
    return () => { window.removeEventListener("keydown", key); document.body.style.overflow = prev; };
  }, [items.length, onClose]);
  const m = items[i];
  if (!m) return null;
  return (
    <div className="rv-lightbox" role="dialog" aria-modal="true" aria-label={t("Review photos and video")} onClick={onClose}>
      <button ref={closeRef} type="button" className="rv-lb-close" onClick={onClose} aria-label={t("Close")}>×</button>
      {i > 0 && <button type="button" className="rv-lb-nav prev" onClick={(e) => { e.stopPropagation(); setI(i - 1); }} aria-label={t("Previous")}>‹</button>}
      <div className="rv-lb-body" onClick={(e) => e.stopPropagation()}>
        {m.kind === "video"
          ? <video key={m.id} src={srcOf(m)} controls autoPlay playsInline />
          // eslint-disable-next-line @next/next/no-img-element
          : <img key={m.id} src={srcOf(m)} alt="" />}
      </div>
      {i < items.length - 1 && <button type="button" className="rv-lb-nav next" onClick={(e) => { e.stopPropagation(); setI(i + 1); }} aria-label={t("Next")}>›</button>}
    </div>
  );
}

function ReviewCard({ r, store, onDelete }: { r: Review; store: string; onDelete?: () => void }) {
  const { t } = useLanguage();
  const [open, setOpen] = useState<number | null>(null);
  return (
    <article className="rv-item">
      <header className="rv-head">
        <Stars value={r.rating} size={15} label={`${r.rating} / 5`} />
        <strong>{r.author}</strong>
        <span className="rv-verified">✓ {t("Purchased")}</span>
        <span className="muted small">{dt(r.createdAt)}</span>
      </header>
      {r.variant && <div className="muted small">{t("Variant")}: {r.variant}</div>}
      {r.comment && <p className="rv-comment">{r.comment}</p>}
      {r.media.length > 0 && (
        <div className="rv-media">
          {r.media.map((m, i) => (
            <MediaThumb key={m.id} store={store} media={m} onOpen={() => setOpen(i)} label={m.kind === "video" ? t("Play video") : `${t("Photo")} ${i + 1}`} />
          ))}
        </div>
      )}
      {r.replyText && (
        <div className="rv-reply">
          <strong>{t("Reply from the store")}</strong>
          <p>{r.replyText}</p>
        </div>
      )}
      {onDelete && <button type="button" className="secondary small" onClick={onDelete}>{t("Delete my review")}</button>}
      {open !== null && <Lightbox items={r.media} start={open} onClose={() => setOpen(null)} srcOf={(m) => reviewMediaUrl(store, m.id)} />}
    </article>
  );
}

/** Reads a video's length in the browser. Resolves null when the browser cannot tell (an unusual codec): the server checks it again. */
function videoSeconds(file: File): Promise<number | null> {
  return new Promise((resolve) => {
    const url = URL.createObjectURL(file);
    const v = document.createElement("video");
    const done = (n: number | null) => { URL.revokeObjectURL(url); resolve(n); };
    v.preload = "metadata";
    v.onloadedmetadata = () => done(Number.isFinite(v.duration) ? v.duration : null);
    v.onerror = () => done(null);
    window.setTimeout(() => done(null), 6000);
    v.src = url;
  });
}

type Picked = { key: string; file: File; url: string; kind: "image" | "video" };

function StarPicker({ value, onChange }: { value: number; onChange: (n: number) => void }) {
  const { t } = useLanguage();
  const [hover, setHover] = useState(0);
  const shown = hover || value;
  const words = ["", "Very poor", "Poor", "Okay", "Good", "Excellent"];
  return (
    <div className="rv-picker" role="radiogroup" aria-label={t("Your rating")} onMouseLeave={() => setHover(0)}>
      {[1, 2, 3, 4, 5].map((n) => (
        <button key={n} type="button" role="radio" aria-checked={value === n} aria-label={`${n} ${n === 1 ? t("star") : t("stars")}`}
          className={n <= shown ? "on" : ""} onMouseEnter={() => setHover(n)} onFocus={() => setHover(n)} onBlur={() => setHover(0)} onClick={() => onChange(n)}>★</button>
      ))}
      <span className="muted small rv-picker-word">{shown ? t(words[shown]) : t("Choose a rating")}</span>
    </div>
  );
}

function ReviewForm({ scope, items, onDone }: { scope: Scope; items: MyReviewState["reviewable"]; onDone: () => void }) {
  const { t } = useLanguage();
  const [line, setLine] = useState(items[0]?.orderItemId ?? "");
  const [rating, setRating] = useState(0);
  const [comment, setComment] = useState("");
  const [picked, setPicked] = useState<Picked[]>([]);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string | null>(null);
  const [sent, setSent] = useState(false);
  const input = useRef<HTMLInputElement>(null);
  const pickedRef = useRef<Picked[]>([]);
  pickedRef.current = picked;
  useEffect(() => { if (!items.some((i) => i.orderItemId === line)) setLine(items[0]?.orderItemId ?? ""); }, [items, line]);
  useEffect(() => () => { pickedRef.current.forEach((p) => URL.revokeObjectURL(p.url)); }, []);

  const isVideo = picked[0]?.kind === "video";

  async function add(files: FileList | null) {
    if (!files || files.length === 0) return;
    setErr(null);
    const list = Array.from(files);
    const first = list[0];
    const videoPicked = first.type.startsWith("video/") || /\.(mp4|mov)$/i.test(first.name);
    if (videoPicked) {
      if (picked.length > 0) { setErr("Add either up to 6 photos or one video, not both"); return; }
      if (list.length > 1) { setErr("Add either up to 6 photos or one video, not both"); return; }
      if (first.size > MAX_VIDEO_BYTES) { setErr("The video must be 25 MB or smaller"); return; }
      const secs = await videoSeconds(first);
      if (secs !== null && secs > MAX_VIDEO_SECONDS + 0.5) { setErr("The video must be 15 seconds or shorter"); return; }
      setPicked([{ key: `${first.name}-${first.size}-${Date.now()}`, file: first, url: URL.createObjectURL(first), kind: "video" }]);
      return;
    }
    if (isVideo) { setErr("Add either up to 6 photos or one video, not both"); return; }
    const next = [...picked];
    for (const f of list) {
      if (!/^image\/(jpeg|png|webp)$/.test(f.type)) { setErr("Only JPEG, PNG or WebP images are accepted"); continue; }
      if (f.size > MAX_PHOTO_BYTES) { setErr("Each photo must be 3 MB or smaller"); continue; }
      if (next.length >= MAX_PHOTOS) { setErr("A review can have at most 6 photos"); break; }
      next.push({ key: `${f.name}-${f.size}-${f.lastModified}-${next.length}`, file: f, url: URL.createObjectURL(f), kind: "image" });
    }
    setPicked(next);
  }

  function removePicked(key: string) {
    setPicked((list) => { list.filter((p) => p.key === key).forEach((p) => URL.revokeObjectURL(p.url)); return list.filter((p) => p.key !== key); });
  }

  async function submit(e: FormEvent) {
    e.preventDefault();
    if (busy) return;
    if (!line) { setErr("Choose which order this review is for"); return; }
    if (rating < 1) { setErr("Choose a star rating"); return; }
    setBusy(true); setErr(null);
    try {
      const form = new FormData();
      form.append("orderItemId", line);
      form.append("rating", String(rating));
      if (comment.trim()) form.append("comment", comment.trim());
      picked.forEach((p) => form.append("files", p.file, p.file.name));
      await upload(scope, "/my/reviews", form);
      picked.forEach((p) => URL.revokeObjectURL(p.url));
      setPicked([]); setComment(""); setRating(0); setSent(true);
      onDone();
    } catch (ex) {
      setErr(ex instanceof Error ? ex.message : "Could not send your review");
    } finally {
      setBusy(false);
    }
  }

  if (sent && items.length === 0) return <p className="rv-thanks" role="status">✓ {t("Thank you! Your review is now on the product page.")}</p>;

  return (
    <form className="rv-form" onSubmit={(e) => void submit(e)}>
      <h3>{t("Write a review")}</h3>
      {sent && <p className="rv-thanks" role="status">✓ {t("Thank you! Your review is now on the product page.")}</p>}
      {items.length > 1 && (
        <label className="field"><span>{t("Which order?")}</span>
          <select value={line} onChange={(e) => setLine(e.target.value)}>
            {items.map((i) => <option key={i.orderItemId} value={i.orderItemId}>{i.orderNumber} · {i.variantName}</option>)}
          </select>
        </label>
      )}
      {items.length === 1 && <p className="muted small">{t("Order")} {items[0].orderNumber} · {items[0].variantName}</p>}
      <StarPicker value={rating} onChange={setRating} />
      <label className="field"><span>{t("Your comment")}</span>
        <textarea rows={4} maxLength={2000} value={comment} onChange={(e) => setComment(e.target.value)} placeholder={t("What did you like or not like about this product?")} />
      </label>
      <div className="stack">
        <div className="row">
          <button type="button" className="secondary small" onClick={() => input.current?.click()} disabled={busy || (!isVideo && picked.length >= MAX_PHOTOS)}>
            ＋ {isVideo ? t("Replace video") : t("Add photos or a video")}
          </button>
          <span className="muted small">{t("Up to 6 photos (3 MB each), or one video of 15 seconds or less (25 MB).")}</span>
        </div>
        <input ref={input} type="file" hidden multiple accept="image/jpeg,image/png,image/webp,video/mp4,video/quicktime"
          onChange={(e) => { void add(e.target.files); e.target.value = ""; }} />
        {picked.length > 0 && (
          <div className="rv-picked">
            {picked.map((p) => (
              <div key={p.key} className="rv-picked-item">
                {p.kind === "video"
                  ? <video src={p.url} muted playsInline controls />
                  // eslint-disable-next-line @next/next/no-img-element
                  : <img src={p.url} alt="" />}
                <button type="button" aria-label={t("Remove")} onClick={() => removePicked(p.key)}>×</button>
              </div>
            ))}
          </div>
        )}
      </div>
      <ErrorText error={err} />
      <div><button disabled={busy || rating < 1}>{busy ? t("Sending…") : t("Send review")}</button></div>
      <p className="muted small">{t("Only the first letter of your name and your last name are shown.")}</p>
    </form>
  );
}

/** Stars, comments, photos and videos of one product, and the form for shoppers whose order was delivered. */
export function ReviewSection({ slug, product, onSummary }: { slug: string; product: string; onSummary?: (average: number, count: number) => void }) {
  const { t } = useLanguage();
  const scope: Scope = `shop:${slug}`;
  const [rating, setRating] = useState(0);
  const [page, setPage] = useState(1);
  const [signedIn, setSignedIn] = useState(false);
  const [checked, setChecked] = useState(false);
  useEffect(() => {
    const check = () => { setSignedIn(getTokens(scope) !== null); setChecked(true); };
    check();
    window.addEventListener("ecom-session", check);
    return () => window.removeEventListener("ecom-session", check);
  }, [scope]);

  const list = useLoad(() => pub<ReviewList>(`/store/${slug}/products/${product}/reviews${qs({ rating, page, pageSize: 8 })}`), [slug, product, rating, page]);
  const mine = useLoad<MyReviewState | null>(
    () => (signedIn ? get<MyReviewState>(scope, `/my/reviews/product/${product}`).catch(() => null) : Promise.resolve(null)),
    [scope, product, signedIn],
  );
  const summary = list.data?.summary;
  useEffect(() => { if (summary && onSummary) onSummary(summary.average, summary.count); }, [summary, onSummary]);
  const reloadAll = () => { void list.reload(); void mine.reload(); };

  const max = useMemo(() => Math.max(1, ...(summary?.histogram ?? [0])), [summary]);
  const hasAny = (summary?.count ?? 0) > 0;
  const mineList = mine.data?.mine ?? [];
  const reviewable = mine.data?.reviewable ?? [];
  // A shopper's own reviews are shown once, under "Your reviews"; the public list leaves them out.
  const mineIds = new Set(mineList.map((r) => r.id));
  const publicItems = (list.data?.items ?? []).filter((r) => !mineIds.has(r.id));

  async function removeMine(id: string) {
    if (!window.confirm(t("Delete your review? You can write a new one afterwards."))) return;
    try { await del(scope, `/my/reviews/${id}`); reloadAll(); } catch { /* the list below stays as it was */ }
  }

  return (
    <section className="card rv-section" id="reviews" aria-labelledby="rv-title">
      <h2 id="rv-title">{t("Ratings and reviews")}</h2>
      <ErrorText error={list.error} />
      <Loading loading={list.loading && !list.data} />
      {list.data && !hasAny && rating === 0 && <Empty>This product has no reviews yet.</Empty>}
      {summary && hasAny && (
        <div className="rv-summary">
          <div className="rv-score">
            <div className="rv-score-num">{summary.average.toFixed(1)}<small>/5</small></div>
            <Stars value={summary.average} size={20} />
            <div className="muted small">{summary.count} {t("reviews")}</div>
          </div>
          <div className="rv-bars" role="group" aria-label={t("Filter by stars")}>
            {[5, 4, 3, 2, 1].map((n) => {
              const c = summary.histogram[n - 1] ?? 0;
              return (
                <button key={n} type="button" className={`rv-bar${rating === n ? " on" : ""}`} aria-pressed={rating === n} disabled={c === 0}
                  onClick={() => { setPage(1); setRating(rating === n ? 0 : n); }}>
                  <span>{n} ★</span>
                  <span className="rv-bar-track"><span style={{ width: `${(c / max) * 100}%` }} /></span>
                  <span className="muted">{c}</span>
                </button>
              );
            })}
            {rating !== 0 && <button type="button" className="link small" onClick={() => { setPage(1); setRating(0); }}>{t("Show all reviews")}</button>}
          </div>
        </div>
      )}

      {signedIn && mineList.length > 0 && (
        <div className="rv-mine">
          <h3>{t("Your reviews")}</h3>
          {mineList.map((r) => <ReviewCard key={r.id} r={r} store={slug} onDelete={() => void removeMine(r.id)} />)}
        </div>
      )}
      {signedIn && reviewable.length > 0 && <ReviewForm scope={scope} items={reviewable} onDone={reloadAll} />}
      {mine.data && reviewable.length === 0 && mineList.length === 0 && (
        <p className="muted small">{t("You can review this product after an order that contains it has been delivered.")}</p>
      )}
      {checked && !signedIn && (
        <p className="muted small"><Link href={`/login?next=${encodeURIComponent(`/s/${slug}/p/${product}`)}`}>{t("Sign in")}</Link> {t("to review this product after your order is delivered.")}</p>
      )}

      {publicItems.length > 0 && (
        <div className="rv-list">
          {publicItems.map((r) => <ReviewCard key={r.id} r={r} store={slug} />)}
        </div>
      )}
      {list.data && hasAny && list.data.items.length === 0 && <Empty>No reviews with this rating.</Empty>}
      {list.data && <Pager page={list.data.page} pageSize={list.data.pageSize} total={list.data.total} onPage={setPage} />}
    </section>
  );
}

/** Back office: a photo or video of a review, fetched with the staff token (a plain link cannot send it). */
export function StaffMedia({ media, onOpen }: { media: ReviewMedia; onOpen?: (url: string) => void }) {
  const [src, setSrc] = useState<string | null>(null);
  useEffect(() => {
    let url: string | null = null;
    let live = true;
    const tok = getTokens("staff");
    fetch(`${API_URL}/reviews/media/${media.id}`, { headers: { ...(tok ? { Authorization: `Bearer ${tok.accessToken}` } : {}), "Accept-Language": getCurrentLanguage() } })
      .then((r) => (r.ok ? r.blob() : Promise.reject(new Error("load"))))
      .then((b) => { url = URL.createObjectURL(b); if (live) setSrc(url); })
      .catch(() => undefined);
    return () => { live = false; if (url) URL.revokeObjectURL(url); };
  }, [media.id]);
  if (!src) return <span className="rv-thumb muted small" style={{ display: "grid", placeItems: "center" }}>…</span>;
  return media.kind === "video"
    ? <video className="rv-staff-media" src={src} controls playsInline preload="metadata" />
    // eslint-disable-next-line @next/next/no-img-element
    : <img className="rv-staff-media" src={src} alt="" onClick={() => onOpen?.(src)} />;
}
