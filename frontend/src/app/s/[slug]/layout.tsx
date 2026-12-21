"use client";
import { LanguageToggle } from "@/components/LanguageToggle";
import { BrandLogo } from "@/components/BrandLogo";
import { useLanguage } from "@/lib/i18n";
import { ThemeToggle } from "@/components/ThemeToggle";
import Link from "next/link";
import { joinStore, logoutShopper } from "@/lib/shopper";
import { useParams, useRouter } from "next/navigation";
import { useEffect, useState, type ReactNode } from "react";
import { ApiError, get, pub, type Scope } from "@/lib/api";
import { useMe, useShopperName, useSignedIn } from "@/lib/hooks";
import { VerifyBanner } from "@/components/AuthForms";
import { ChatWidget } from "@/components/ChatWidget";
import type { CartView } from "@/lib/types";
export default function ShopLayout({ children }: { children: ReactNode }) {
  const { t } = useLanguage();
  const { slug } = useParams<{ slug: string }>(); const scope: Scope = `shop:${slug}`; const router = useRouter();
  const { signedIn, ready } = useSignedIn(scope); const { me } = useMe(scope); const shopperName = useShopperName();
  const [count, setCount] = useState(0); const [storeName, setStoreName] = useState<string | null>(null); const [unavailable, setUnavailable] = useState(false);
  useEffect(() => { let live = true; pub<{ name: string }>(`/store/${slug}`).then(s => { if (live) setStoreName(s.name); }).catch(e => { if (e instanceof ApiError && e.status === 404) setUnavailable(true); }); return () => { live = false; }; }, [slug]);
  useEffect(() => { void joinStore(slug).catch(() => undefined); }, [slug]);
  useEffect(() => { try { window.localStorage.setItem("ecom.lastShop", slug); } catch { /* optional */ } }, [slug]);
  useEffect(() => { if (!signedIn) { setCount(0); return; } const load = () => get<CartView>(scope, "/cart").then(c => setCount(c.lines.reduce((n, l) => n + l.quantity, 0))).catch(() => setCount(0)); void load(); window.addEventListener("ecom-cart", load); return () => window.removeEventListener("ecom-cart", load); }, [scope, signedIn]);
  return <>
    <div className="topbar shop-topbar"><div className="wrap shop-nav">
      <Link href="/" className="brand fpt-brand mosa-header-brand" aria-label={t("Back to MOSA home")} title={t("Back to MOSA home")}><BrandLogo size="md" variant="inverse" /></Link>
      <nav className="shop-main-nav"><Link href="/">{t("Home")}</Link><Link href={`/s/${slug}`}>{t("Shop home")}</Link><Link href={`/s/${slug}#products`}>{t("Products")}</Link></nav><span className="grow" /><LanguageToggle /><ThemeToggle />
      <Link className="shop-cart-link" href={`/s/${slug}/cart`}><span aria-hidden>{t("🛒")}</span> {t("Cart")}{count > 0 ? <b className="cart-count">{count}</b> : null}</Link>
      {ready && signedIn ? <><Link href={`/s/${slug}/orders`}>{t("Orders")}</Link><Link href={`/s/${slug}/account`}>{t("Membership")}</Link><Link href="/account" className="shop-account-link" aria-label={shopperName ? `${t("Account")}: ${shopperName}` : t("Account")} title={shopperName ? `${t("Account")}: ${shopperName}` : t("Account")}><span className="shop-account-name">{shopperName ?? t("Account")}</span></Link><button className="secondary small" onClick={async () => { await logoutShopper(); router.push("/"); }}>{t("Sign out")}</button></> : ready && <><Link href={`/login?next=${encodeURIComponent(`/s/${slug}`)}`}>{t("Sign in")}</Link><Link className="btn small accent" href={`/register?next=${encodeURIComponent(`/s/${slug}`)}`}>{t("Create account")}</Link></>}
    </div></div>
    <main className="wrap shop-content">{me && !unavailable && <VerifyBanner me={me} scope={scope} />}{unavailable ? <div className="card stack"><h1>{t("Store Currently Unavailable")}</h1><p className="muted">{t("This store may be temporarily closed. Please check back later.")}</p><div><Link className="btn" href="/">{t("Explore other stores")}</Link></div></div> : children}</main>
    <footer className="footer"><div className="wrap shop-footer"><span>{storeName ?? slug}</span><span className="shop-powered"><span>{t("Powered by")}</span><BrandLogo size="xs" /></span><Link href="/">{t("Explore other stores")}</Link></div></footer>
    {!unavailable && <ChatWidget slug={slug} />}
  </>;
}
