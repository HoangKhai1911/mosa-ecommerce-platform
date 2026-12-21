"use client";
import Link from "next/link";
import { useState } from "react";
import { get, post, qs } from "@/lib/api";
import { dt } from "@/lib/format";
import { can, useLoad, useMe } from "@/lib/hooks";
import { useLanguage } from "@/lib/i18n";
import type { Page, StaffReview } from "@/lib/types";
import { Empty, ErrorText, Loading, Pager } from "@/components/ui";
import { Stars, StaffMedia } from "@/components/Reviews";

const STATUSES = ["", "visible", "hidden"] as const;

function Row({ r, store, canHide, onChanged }: { r: StaffReview; store: string | null; canHide: boolean; onChanged: () => void }) {
  const { t } = useLanguage();
  const [text, setText] = useState(r.replyText ?? "");
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string | null>(null);
  const [zoom, setZoom] = useState<string | null>(null);

  async function run(fn: () => Promise<unknown>) {
    setBusy(true); setErr(null);
    try { await fn(); onChanged(); } catch (e) { setErr(e instanceof Error ? e.message : "Something went wrong"); } finally { setBusy(false); }
  }
  const hidden = r.status === "hidden";
  return (
    <div className="card rv-staff-row">
      <div className="row between">
        <div className="row">
          <Stars value={r.rating} size={16} label={`${r.rating} / 5`} />
          <strong>{r.customer}</strong>
          {store ? <Link href={`/s/${store}/p/${r.productSlug}`} target="_blank" className="small">{r.productName}</Link> : <span className="small">{r.productName}</span>}
          {hidden && <span className="badge bad">{t("Hidden")}</span>}
        </div>
        <span className="muted small">{dt(r.createdAt)}</span>
      </div>
      {r.variant && <div className="muted small">{t("Variant")}: {r.variant}</div>}
      {r.comment ? <p style={{ margin: 0, whiteSpace: "pre-wrap", overflowWrap: "anywhere" }}>{r.comment}</p> : <p className="muted small" style={{ margin: 0 }}>{t("No comment")}</p>}
      {r.media.length > 0 && <div className="rv-media">{r.media.map((m) => <StaffMedia key={m.id} media={m} onOpen={setZoom} />)}</div>}
      {zoom && (
        <div className="rv-lightbox" role="dialog" aria-modal="true" onClick={() => setZoom(null)}>
          <button type="button" className="rv-lb-close" onClick={() => setZoom(null)} aria-label={t("Close")}>×</button>
          <div className="rv-lb-body">{/* eslint-disable-next-line @next/next/no-img-element */}<img src={zoom} alt="" /></div>
        </div>
      )}
      <label className="field"><span>{r.replyText ? t("Your public reply") : t("Reply in public")}</span>
        <textarea rows={2} maxLength={1000} value={text} onChange={(e) => setText(e.target.value)} placeholder={t("Thank the customer or explain how you will fix the problem. Everyone can read this.")} />
      </label>
      <ErrorText error={err} />
      <div className="row">
        <button disabled={busy || text.trim() === (r.replyText ?? "")} onClick={() => void run(() => post("staff", `/reviews/${r.id}/reply`, { text: text.trim() }))}>
          {r.replyText && text.trim() === "" ? t("Remove reply") : t("Save reply")}
        </button>
        {canHide && (
          <button className="secondary" disabled={busy} onClick={() => {
            if (!hidden && !window.confirm(t("Hide this review from the product page? Its stars no longer count in the average."))) return;
            void run(() => post("staff", `/reviews/${r.id}/visibility`, { hidden: !hidden }));
          }}>{hidden ? t("Show again") : t("Hide review")}</button>
        )}
      </div>
    </div>
  );
}

export default function ReviewsPage() {
  const { t } = useLanguage();
  const { me } = useMe("staff");
  const [status, setStatus] = useState<(typeof STATUSES)[number]>("");
  const [rating, setRating] = useState(0);
  const [unreplied, setUnreplied] = useState(false);
  const [page, setPage] = useState(1);
  const { data, error, loading, reload } = useLoad(
    () => get<Page<StaffReview>>("staff", `/reviews${qs({ status, rating: rating || undefined, unreplied: unreplied || undefined, page, pageSize: 10 })}`),
    [status, rating, unreplied, page],
  );
  return (
    <div className="stack">
      <h1>{t("Reviews")}</h1>
      <p className="muted">{t("Star ratings, comments, photos and videos from shoppers whose order was delivered. Everyone can read your replies. Hiding a review removes it, and its stars, from the product page.")}</p>
      <div className="row">
        {STATUSES.map((s) => (
          <button key={s || "all"} className={status === s ? "" : "secondary"} onClick={() => { setPage(1); setStatus(s); }}>
            {s === "" ? t("All") : s === "visible" ? t("Visible") : t("Hidden")}
          </button>
        ))}
        <select style={{ width: "auto" }} aria-label={t("Stars")} value={rating} onChange={(e) => { setPage(1); setRating(Number(e.target.value)); }}>
          <option value={0}>{t("Any rating")}</option>
          {[5, 4, 3, 2, 1].map((n) => <option key={n} value={n}>{n} ★</option>)}
        </select>
        <label className="row" style={{ gap: 6 }}><input type="checkbox" checked={unreplied} onChange={(e) => { setPage(1); setUnreplied(e.target.checked); }} />{t("Not answered yet")}</label>
      </div>
      <ErrorText error={error} />
      <Loading loading={loading && !data} />
      {data && data.items.length === 0 && <Empty>No reviews match these filters yet.</Empty>}
      {data?.items.map((r) => <Row key={`${r.id}-${r.status}-${r.replyText ?? ""}`} r={r} store={me?.tenantSlug ?? null} canHide={!!me && can(me, "product.write")} onChanged={() => void reload()} />)}
      {data && <Pager page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />}
    </div>
  );
}
