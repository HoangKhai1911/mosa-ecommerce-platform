"use client";
import { getCurrentLanguage } from "@/lib/locale";
import { useLanguage } from "@/lib/i18n";
import { useEffect, useState } from "react";
import { API_URL, del, get, getTokens, upload } from "@/lib/api";
import { useLoad } from "@/lib/hooks";
import type { ProductImageRow } from "@/lib/types";
import { ErrorText } from "@/components/ui";

/** The back office sends the sign-in token with every request, so photos are fetched and shown from a local copy. */
function StaffPhoto({ productId, id }: { productId: string; id: string }) {
  const { t } = useLanguage();
  const [src, setSrc] = useState<string | null>(null);
  useEffect(() => {
    let url: string | null = null;
    let live = true;
    const t = getTokens("staff");
    fetch(`${API_URL}/catalog/products/${productId}/images/${id}/file`, { headers: t ? { Authorization: `Bearer ${t.accessToken}`, "Accept-Language": getCurrentLanguage() } : { "Accept-Language": getCurrentLanguage() } })
      .then((r) => (r.ok ? r.blob() : Promise.reject(new Error("load"))))
      .then((b) => { url = URL.createObjectURL(b); if (live) setSrc(url); })
      .catch(() => undefined);
    return () => { live = false; if (url) URL.revokeObjectURL(url); };
  }, [productId, id]);
  // eslint-disable-next-line @next/next/no-img-element
  return src ? <img src={src} alt={t("Product photo")} /> : <div className="muted small" style={{ aspectRatio: "1" }}>{t("Loading…")}</div>;
}

export function ProductPhotos({ productId, writable }: { productId: string; writable: boolean }) {
  const { t } = useLanguage();
  const imgs = useLoad(() => get<ProductImageRow[]>("staff", `/catalog/products/${productId}/images`), [productId]);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string | null>(null);

  async function add(files: FileList | null) {
    if (!files || files.length === 0) return;
    setErr(null); setBusy(true);
    try {
      for (const f of Array.from(files)) {
        const form = new FormData();
        form.append("file", f);
        await upload("staff", `/catalog/products/${productId}/images`, form);
      }
      await imgs.reload();
    } catch (e) { setErr(e instanceof Error ? e.message : "Upload failed"); await imgs.reload(); }
    finally { setBusy(false); }
  }

  async function remove(id: string) {
    if (!window.confirm(t("Remove this photo?"))) return;
    setErr(null);
    try { await del("staff", `/catalog/products/${productId}/images/${id}`); await imgs.reload(); }
    catch (e) { setErr(e instanceof Error ? e.message : "Could not remove the photo"); }
  }

  const list = imgs.data ?? [];
  return (
    <section className="card stack">
      <h2>{t("Photos")}</h2>
      <p className="muted small">{t("The first photo is shown on product cards. JPEG, PNG or WebP, up to 3 MB each, at most 6 per product.")}</p>
      <ErrorText error={imgs.error ?? err} />
      {list.length === 0 && <p className="muted">{t("No photos yet. Shoppers see the product's first letter until you add one.")}</p>}
      <div className="photo-grid">
        {list.map((i, idx) => (
          <figure key={i.id}>
            <StaffPhoto productId={productId} id={i.id} />
            <div className="row between"><span className="muted small">{idx === 0 ? t("Cover") : `Photo ${idx + 1}`}</span>{writable && <button className="secondary small" onClick={() => void remove(i.id)}>{t("Remove")}</button>}</div>
          </figure>
        ))}
      </div>
      {writable && list.length < 6 && (
        <div><input type="file" multiple accept="image/jpeg,image/png,image/webp" disabled={busy} onChange={(e) => { void add(e.target.files); e.target.value = ""; }} />{busy && <span className="muted small"> {t("Uploading…")}</span>}</div>
      )}
    </section>
  );
}
