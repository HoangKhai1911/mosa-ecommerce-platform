"use client";
import { useLanguage } from "@/lib/i18n";
import Link from "next/link";
import { useParams } from "next/navigation";
import { useEffect, useState } from "react";
import { pub, qs } from "@/lib/api";
import { vnd } from "@/lib/format";
import { ProductArt } from "@/components/ProductArt";
import { useLoad } from "@/lib/hooks";
import { pageParam, readParams, writeParams } from "@/lib/urlState";
import type { Page, ProductCard, StoreCategory, StoreProfile } from "@/lib/types";
import { RatingLine, SellerFacts } from "@/components/Reviews";
import { Empty, ErrorText, Loading, Pager } from "@/components/ui";

export default function ShopHome() {
  const { t } = useLanguage();
  const { slug } = useParams<{ slug: string }>();
  const [q, setQ] = useState("");
  const [applied, setApplied] = useState("");
  const [category, setCategory] = useState("");
  const [page, setPage] = useState(1);
  const [ready, setReady] = useState(false);
  // The search, category and page live in the address bar, so refreshing or sharing the link keeps the same list.
  useEffect(() => {
    const sp = readParams();
    const initial = sp.get("q")?.trim() ?? "";
    setQ(initial); setApplied(initial);
    setCategory(sp.get("category") ?? "");
    setPage(pageParam(sp));
    setReady(true);
  }, []);
  useEffect(() => { if (ready) writeParams({ q: applied, category, page }); }, [ready, applied, category, page]);
  const info = useLoad(() => pub<StoreProfile>(`/store/${slug}`), [slug]);
  const cats = useLoad(() => pub<StoreCategory[]>(`/store/${slug}/categories`), [slug]);
  const prods = useLoad<Page<ProductCard> | null>(
    () => (ready ? pub<Page<ProductCard>>(`/store/${slug}/products${qs({ q: applied, category, page, pageSize: 12 })}`) : Promise.resolve(null)),
    [slug, applied, category, page, ready],
  );
  const filtered = applied !== "" || category !== "";

  return (
    <div>
      <section className="shop-hero">
        <h1>{info.data?.name ?? slug}</h1>
        {info.data && <SellerFacts profile={info.data} slug={slug} />}
        <form className="search" role="search" onSubmit={(e) => { e.preventDefault(); setPage(1); setApplied(q.trim()); }}>
          <input aria-label={t("Search products")} placeholder={t("Search this store")} value={q} onChange={(e) => setQ(e.target.value)} />
          {(cats.data ?? []).length > 0 && (
            <select aria-label={t("Category")} value={category} onChange={(e) => { setPage(1); setCategory(e.target.value); }}>
              <option value="">{t("All categories")}</option>
              {cats.data!.map((c) => <option key={c.slug} value={c.slug}>{c.name}</option>)}
            </select>
          )}
          <button>{t("Search")}</button>
        </form>
      </section>
      <ErrorText error={prods.error} />
      <Loading loading={prods.loading && !prods.data} />
      {prods.data && prods.data.items.length === 0 && (
        <Empty>{filtered ? t("No matching products found. Try another search term or clear the category filter.") : t("This store has no products yet. Please check back later.")}</Empty>
      )}
      <div className="products" id="products">
        {(prods.data?.items ?? []).map((p) => (
          <Link key={p.id} href={`/s/${slug}/p/${p.slug}`} className="tile product-card">
            <ProductArt store={slug} name={p.name} imageId={p.imageId}>
              {!p.inStock && <span className="badge bad">{t("Out of stock")}</span>}
            </ProductArt>
            <div className="product-card-body"><div className="tile-name">{p.name}</div><div className="card-rating"><RatingLine rating={p.rating} count={p.reviewCount} /></div><div className="tile-price">{vnd(p.minPriceVnd)}</div></div>
          </Link>
        ))}
      </div>
      {prods.data && <Pager page={prods.data.page} pageSize={prods.data.pageSize} total={prods.data.total} onPage={setPage} />}
    </div>
  );
}
