"use client";
import { LanguageToggle } from "@/components/LanguageToggle";
import { BrandLogo } from "@/components/BrandLogo";
import { useLanguage } from "@/lib/i18n";
import Link from "next/link";
import { useEffect, useState, type FormEvent, type ReactNode } from "react";
import { SellerDialog } from "@/components/SellerDialog";
import { ThemeToggle } from "@/components/ThemeToggle";
import { logoutShopper } from "@/lib/shopper";
import { useShopperName, useSignedIn } from "@/lib/hooks";

type SiteHeaderProps = {
  children?: ReactNode;
  searchValue?: string;
  onSearchChange?: (value: string) => void;
  onSearchSubmit?: () => void;
};

/**
 * Shared retail-style storefront header. The search callbacks are optional:
 * the homepage controls its search state, while other pages can submit a
 * site-wide query back to the marketplace without changing any API contract.
 */
export function SiteHeader({ children, searchValue, onSearchChange, onSearchSubmit }: SiteHeaderProps) {
  const { t } = useLanguage();
  const [sell, setSell] = useState(false);
  const [localQuery, setLocalQuery] = useState("");
  const [lastShop, setLastShop] = useState<string | null>(null);
  const { signedIn, ready } = useSignedIn("shopper");
  const shopperName = useShopperName();

  useEffect(() => {
    const readLastShop = () => {
      try {
        const value = window.localStorage.getItem("ecom.lastShop");
        setLastShop(value && /^[a-z0-9-]+$/i.test(value) ? value : null);
      } catch {
        setLastShop(null);
      }
    };
    readLastShop();
    window.addEventListener("storage", readLastShop);
    return () => window.removeEventListener("storage", readLastShop);
  }, []);
  const controlled = searchValue !== undefined;
  const query = controlled ? searchValue : localQuery;

  function submitSearch(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (onSearchSubmit) {
      onSearchSubmit();
      return;
    }
    if (controlled) return;
    const value = localQuery.trim();
    window.location.assign(value ? `/?q=${encodeURIComponent(value)}` : "/");
  }

  const ordersHref = lastShop
    ? (signedIn ? `/s/${lastShop}/orders` : `/login?next=${encodeURIComponent(`/s/${lastShop}/orders`)}`)
    : "/account";

  return (
    <>
      <header className="topbar fpt-topbar mosa-retail-header">
        <div className="wrap fpt-topbar-main mosa-header-main">
          <Link href="/" className="brand fpt-brand mosa-header-brand" aria-label="MOSA home">
            <BrandLogo size="md" variant="inverse" />
          </Link>

          <form className="site-search mosa-global-search" role="search" onSubmit={submitSearch}>
            <input
              aria-label={t("Search products")}
              placeholder={t("Search for products, stores, brands...")}
              value={query}
              onChange={(event) => controlled ? onSearchChange?.(event.target.value) : setLocalQuery(event.target.value)}
            />
            <button type="submit" aria-label={t("Search")} title={t("Search")}>
              <svg viewBox="0 0 24 24" width="20" height="20" fill="none" stroke="currentColor" strokeWidth="2.2" strokeLinecap="round" aria-hidden>
                <circle cx="10.8" cy="10.8" r="6.6" />
                <path d="m16 16 4.5 4.5" />
              </svg>
            </button>
          </form>

          <div className="mosa-header-shortcuts">
            {lastShop ? (
              <>
                <Link href={ordersHref} className="mosa-header-utility" title={t("Track order")}>
                  <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M3 7h12v11H3zM15 10h3.5l2.5 3v5h-6"/><circle cx="7.5" cy="19" r="1.8"/><circle cx="18" cy="19" r="1.8"/></svg>
                  <span>{t("Track order")}</span>
                </Link>
                <Link href={`/s/${lastShop}`} className="mosa-header-utility" title={t("Help center")}>
                  <svg viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="12" r="9"/><path d="M9.4 9a2.7 2.7 0 1 1 4.8 1.7c-1.2 1.1-2.2 1.4-2.2 3"/><path d="M12 17.4h.01"/></svg>
                  <span>{t("Help center")}</span>
                </Link>
              </>
            ) : (
              <button type="button" className="mosa-header-utility mosa-seller-shortcut" title={t("Sell on MOSA")} onClick={() => setSell(true)}>
                <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M3 10h18l-1.5-5h-15zM5 10v9h14v-9M9 19v-5h6v5M3 10c0 2 3 2 3 0 0 2 3 2 3 0 0 2 3 2 3 0 0 2 3 2 3 0 0 2 3 2 3 0"/></svg>
                <span>{t("Sell on MOSA")}</span>
              </button>
            )}
          </div>

          <div className="fpt-header-actions mosa-header-actions">
            <div className="fpt-header-tools">
              <LanguageToggle />
              <ThemeToggle />
            </div>
            {ready && signedIn ? (
              <div className="fpt-account-actions mosa-account-pill">
                <Link href="/account" className="fpt-header-action mosa-account-link" aria-label={shopperName ? `${t("Account")}: ${shopperName}` : t("Account")} title={shopperName ? `${t("Account")}: ${shopperName}` : t("Account")}>
                  <svg className="mosa-person-icon" viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="8" r="4" /><path d="M4.5 20.5c.6-4 3.8-6 7.5-6s6.9 2 7.5 6" /></svg>
                  <span className="mosa-account-name">{shopperName ?? t("Account")}</span>
                </Link>
                <button type="button" className="fpt-signout" onClick={() => void logoutShopper()}>{t("Sign out")}</button>
              </div>
            ) : (
              <div className="fpt-account-actions mosa-account-pill">
                <Link href="/login" className="fpt-header-action" aria-label={t("Sign in")}>
                  <svg className="mosa-person-icon" viewBox="0 0 24 24" aria-hidden="true"><circle cx="12" cy="8" r="4" /><path d="M4.5 20.5c.6-4 3.8-6 7.5-6s6.9 2 7.5 6" /></svg>
                  <span>{t("Sign in")}</span>
                </Link>
                <Link className="fpt-register-link" href="/register">{t("Create account")}</Link>
              </div>
            )}
            {lastShop ? (
              <Link href={`/s/${lastShop}/cart`} className="mosa-header-cart" aria-label={t("Cart")} title={t("Cart")}>
                <svg viewBox="0 0 24 24" aria-hidden="true"><path d="M3 4h2l2.2 11.1a2 2 0 0 0 2 1.6h8.6a2 2 0 0 0 1.9-1.4L22 8H6"/><circle cx="10" cy="20" r="1.3"/><circle cx="18" cy="20" r="1.3"/></svg>
                <span>{t("Cart")}</span>
              </Link>
            ) : null}
          </div>
        </div>
        {children ? <div className="fpt-subnav mosa-category-shell"><div className="wrap">{children}</div></div> : null}
      </header>
      <SellerDialog open={sell} onClose={() => setSell(false)} />
    </>
  );
}
