"use client";
import { useLanguage } from "@/lib/i18n";
import Link from "next/link";
import { useParams, useRouter } from "next/navigation";
import { useCallback, useMemo, useState } from "react";
import { pub, put, getTokens, type Scope } from "@/lib/api";
import { imageUrl, vnd } from "@/lib/format";
import { ProductArt } from "@/components/ProductArt";
import { useLoad } from "@/lib/hooks";
import { usePageTitle } from "@/components/TitleSync";
import type { ProductDetail, StoreCategory, StoreProfile } from "@/lib/types";
import { ReviewSection, SellerFacts, Stars } from "@/components/Reviews";
import { Alert, ErrorText, Loading } from "@/components/ui";

export default function ProductPage() {
  const { t } = useLanguage();
  const { slug, product } = useParams<{ slug: string; product: string }>();
  const scope: Scope = `shop:${slug}`;
  const router = useRouter();
  const { data, error, loading } = useLoad(() => pub<ProductDetail>(`/store/${slug}/products/${product}`), [slug, product]);
  const cats = useLoad(() => pub<StoreCategory[]>(`/store/${slug}/categories`), [slug]);
  const seller = useLoad(() => pub<StoreProfile>(`/store/${slug}`), [slug]);
  const [stars, setStars] = useState<{ average: number; count: number } | null>(null);
  const onSummary = useCallback((average: number, count: number) => setStars({ average, count }), []);
  usePageTitle(data?.name);
  const [variantId, setVariantId] = useState("");
  const [qty, setQty] = useState(1);
  const [photo, setPhoto] = useState(0);
  const [msg, setMsg] = useState<string | null>(null);
  const [err, setErr] = useState<string | null>(null);
  const [adding, setAdding] = useState(false);
  const variants = data?.variants ?? [];
  const selected = useMemo(() => {
    if (!variants.length) return undefined;
    return variants.find((v) => v.id === variantId) ?? variants.find((v) => v.available > 0) ?? variants[0];
  }, [variants, variantId]);
  const totalAvailable = variants.reduce((sum, v) => sum + Math.max(0, v.available), 0);
  const images = data?.images ?? [];
  const currentImage = images[photo] ?? null;

  async function add(goToCart = false) {
    if (!selected || selected.available <= 0) return;
    if (!getTokens(scope)) {
      router.push(`/login?next=${encodeURIComponent(`/s/${slug}/p/${product}`)}`);
      return;
    }
    setErr(null);
    setMsg(null);
    setAdding(true);
    try {
      await put(scope, "/cart/items", { variantId: selected.id, quantity: Math.min(qty, selected.available), add: true });
      window.dispatchEvent(new Event("ecom-cart"));
      if (goToCart) router.push(`/s/${slug}/cart`);
      else setMsg(t("Product added to your cart."));
    } catch (e) {
      setErr(e instanceof Error ? e.message : "Unable to add the product to your cart.");
    } finally {
      setAdding(false);
    }
  }

  return (
    <div className="product-detail-page">
      <nav className="detail-breadcrumb" aria-label={t("Breadcrumb")}>
        <Link href={`/s/${slug}`}>{t("Store")}</Link><span aria-hidden>{t("›")}</span><span>{t("Product")}</span><span aria-hidden>{t("›")}</span><strong>{data?.name ?? t("Product details")}</strong>
      </nav>
      <ErrorText error={error} />
      <Loading loading={loading} />
      {data && (
        <>
          <div className="detail detail-redesign">
            <section className="gallery detail-gallery" aria-label={t("Product images")}>
              <div className="detail-main-photo">
                <ProductArt store={slug} name={data.name} imageId={currentImage} />
                <span className={`stock-ribbon ${totalAvailable > 0 ? "in-stock" : "out-stock"}`}>
                  <span className="stock-dot" />{totalAvailable > 0 ? t("In stock") : t("Out of stock")}
                </span>
              </div>
              {images.length > 1 && (
                <div className="thumbs detail-thumbs">
                  {images.map((id, i) => (
                    <button key={id} type="button" className={`thumb${i === photo ? " on" : ""}`} aria-label={`View image ${i + 1}`} aria-pressed={i === photo} onClick={() => setPhoto(i)}>
                      {/* eslint-disable-next-line @next/next/no-img-element */}
                      <img src={imageUrl(slug, id)} alt={`${data.name} - image ${i + 1}`} />
                    </button>
                  ))}
                </div>
              )}
              <div className="detail-assurance">
                <div><span className="assurance-icon assurance-blue">{t("↗")}</span><span><strong>{t("Convenient ordering")}</strong><small>{t("A smooth checkout on MOSA")}</small></span></div>
                <div><span className="assurance-icon assurance-green">{t("✓")}</span><span><strong>{t("Transparent information")}</strong><small>{t("Store-specific prices and availability")}</small></span></div>
              </div>
            </section>

            <section className="buy detail-buy">
              <div className="detail-kicker"><span className="detail-kicker-dot" /> {t("PRODUCT DETAILS")}</div>
              <h1>{data.name}</h1>
              {stars && stars.count > 0 && (
                <a className="rv-line" href="#reviews" style={{ fontSize: ".9rem", marginBottom: 6, display: "inline-flex" }}>
                  <Stars value={stars.average} size={16} /><b>{stars.average.toFixed(1)}</b><span className="muted">({stars.count} {t("reviews")})</span>
                </a>
              )}
              {seller.data && <SellerFacts profile={seller.data} slug={slug} link />}
              <div className="detail-meta">
                {data.categorySlug && <span className="detail-category">{t("Category:")}{" "}{cats.data?.find((c) => c.slug === data.categorySlug)?.name ?? data.categorySlug.replace(/[-_]/g, " ")}</span>}
                <span className="detail-stock-text">{totalAvailable > 0 ? `${totalAvailable} ${t("available")}` : t("Currently unavailable")}</span>
              </div>

              <div className="detail-price-panel">
                {selected ? <>
                  <div className="detail-price-label">{t("Price")}</div>
                  <div className="big-price detail-price">{vnd(selected.priceVnd)}
                    {selected.compareAtPriceVnd && selected.compareAtPriceVnd > selected.priceVnd && <span className="strike">{vnd(selected.compareAtPriceVnd)}</span>}
                  </div>
                  {selected.compareAtPriceVnd && selected.compareAtPriceVnd > selected.priceVnd && <span className="discount-note">{t("Save")}{" "}{vnd(selected.compareAtPriceVnd - selected.priceVnd)}</span>}
                </> : <div className="muted">{t("No product variants are currently available.")}</div>}
              </div>

              {data.description && <div className="detail-description"><h2>{t("Product description")}</h2><p>{data.description}</p></div>}

              <div className="detail-divider" />
              <div className="detail-options">
                <label className="field detail-field"><span>{t("Product variant")}</span>
                  <select value={selected?.id ?? ""} onChange={(e) => { setVariantId(e.target.value); setQty(1); setMsg(null); }} disabled={!variants.length}>
                    {variants.map((v) => <option key={v.id} value={v.id} disabled={v.available <= 0}>{v.name}{v.available <= 0 ? t(" · Out of stock") : ` · ${v.available} ${t("available")}`}</option>)}
                  </select>
                </label>
                <div className="detail-quantity-row">
                  <span className="detail-label">{t("Quantity")}</span>
                  <div className="quantity-control">
                    <button type="button" className="quantity-step" aria-label={t("Decrease quantity")} disabled={qty <= 1} onClick={() => setQty((n) => Math.max(1, n - 1))}>{t("−")}</button>
                    <input aria-label={t("Product quantity")} type="number" min={1} max={Math.max(1, selected?.available ?? 99)} value={qty} onChange={(e) => setQty(Math.max(1, Math.min(selected?.available || 99, Number(e.target.value) || 1)))} />
                    <button type="button" className="quantity-step" aria-label={t("Increase quantity")} disabled={!selected || qty >= selected.available} onClick={() => setQty((n) => Math.min(selected?.available ?? 99, n + 1))}>{t("+")}</button>
                  </div>
                  <span className="muted small">{selected ? `${selected.available} ${t("available")}` : t("")}</span>
                </div>
              </div>

              <div className="detail-actions">
                <button className="secondary detail-add" type="button" disabled={adding || !selected || selected.available <= 0} onClick={() => void add()}>{adding ? t("Adding…") : <><span aria-hidden>{t("＋")}</span> {t("Add to cart")}</>}</button>
                <button className="accent detail-buy-now" type="button" disabled={adding || !selected || selected.available <= 0} onClick={() => void add(true)}>{adding ? t("Adding…") : <>{t("Add and view cart")}{" "}<span aria-hidden>{t("→")}</span></>}</button>
              </div>
              {msg && <Alert kind="ok">{msg} <Link href={`/s/${slug}/cart`}>{t("View cart")}</Link></Alert>}
              <ErrorText error={err} />
              <p className="detail-footnote">{t("The requested quantity cannot exceed the available stock for the selected variant.")}</p>
            </section>
          </div>
          <ReviewSection slug={slug} product={product} onSummary={onSummary} />
          <section className="detail-bottom-card">
            <div><span className="detail-bottom-icon">{t("✦")}</span><span><strong>{t("Easy shopping")}</strong><small>{t("Choose a variant and quantity before adding the item to your cart.")}</small></span></div>
            <div><span className="detail-bottom-icon blue">{t("⌂")}</span><span><strong>{t("Store-managed fulfillment")}</strong><small>{t("Your order is handled by this store.")}</small></span></div>
            <Link href={`/s/${slug}`}>{t("← Continue browsing products")}</Link>
          </section>
        </>
      )}
    </div>
  );
}
