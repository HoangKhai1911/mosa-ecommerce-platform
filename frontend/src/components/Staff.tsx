"use client";
import { ThemeToggle } from "@/components/ThemeToggle";
import { BrandLogo } from "@/components/BrandLogo";
import Link from "next/link";
import { usePathname, useRouter } from "next/navigation";
import { useEffect, type ReactNode } from "react";
import { logout } from "@/lib/api";
import { can, useMe } from "@/lib/hooks";
import { useLanguage } from "@/lib/i18n";
import { VerifyBanner } from "@/components/AuthForms";
import { loginPath } from "@/lib/portal";
import { Loading } from "./ui";
import type { Me } from "@/lib/types";

type Item = { href: string; text: string; perm: string; group: string };
const ITEMS: Item[] = [
  { href: "/dashboard", text: "Overview", perm: "", group: "" },
  { href: "/dashboard/approvals", text: "Proposals & approvals", perm: "change.request|change.approve", group: "" },
  { href: "/dashboard/orders", text: "Orders", perm: "order.read", group: "Sales" },
  { href: "/dashboard/products", text: "Products", perm: "product.read", group: "Sales" },
  { href: "/dashboard/inventory", text: "Inventory", perm: "product.read", group: "Sales" },
  { href: "/dashboard/locations", text: "Branches & warehouses", perm: "warehouse.manage", group: "Sales" },
  { href: "/dashboard/coupons", text: "Coupons", perm: "promotion.read|promotion.manage", group: "Customers" },
  { href: "/dashboard/loyalty", text: "VIP & points", perm: "loyalty.read", group: "Customers" },
  { href: "/dashboard/chat", text: "Customer chat", perm: "chat.reply", group: "Customers" },
  { href: "/dashboard/complaints", text: "Complaints", perm: "chat.reply", group: "Customers" },
  { href: "/dashboard/reviews", text: "Reviews", perm: "chat.reply", group: "Customers" },
  { href: "/dashboard/assistant", text: "AI assistant", perm: "ai.configure", group: "Customers" },
  { href: "/dashboard/payments", text: "Payments & refunds", perm: "payment.read", group: "Insights" },
  { href: "/dashboard/reports", text: "Reports", perm: "report.read", group: "Insights" },
  { href: "/dashboard/audit", text: "Audit log", perm: "audit.read", group: "Insights" },
  { href: "/dashboard/data", text: "Data export / import", perm: "data.export", group: "Insights" },
  { href: "/dashboard/staff", text: "Staff & roles", perm: "staff.manage", group: "Store" },
  { href: "/dashboard/delivery", text: "Delivery times", perm: "company.read", group: "Store" },
  { href: "/dashboard/billing", text: "Plan & billing", perm: "company.read", group: "Store" },
  { href: "/dashboard/verification", text: "Business verification", perm: "company.read", group: "Store" },
  { href: "/dashboard/settings", text: "Store settings", perm: "company.read", group: "Store" },
];

export const menuFor = (me: Me) => ITEMS.filter((i) => i.perm === "" || can(me, i.perm));

/** The menu entry that owns a path (longest matching href), so deep links like /dashboard/orders/123 follow their section. */
const sectionFor = (path: string) =>
  ITEMS.filter((i) => path === i.href || path.startsWith(i.href + "/")).sort((a, b) => b.href.length - a.href.length)[0];

/** Wraps every back-office page: redirects to /login, routes platform admins away, shows menus by permission. */
export function StaffShell({ children }: { children: (me: Me) => ReactNode }) {
  const { t } = useLanguage();
  const { me, ready, signedIn } = useMe("staff");
  const router = useRouter();
  const path = usePathname();

  useEffect(() => {
    if (!ready) return;
    if (!signedIn || !me) router.replace(loginPath());
    else if (me.mustChangePassword) router.replace("/change-password");
    else if (me.userType === "PlatformAdmin") router.replace("/platform");
    else if (me.userType === "Customer") router.replace(loginPath());
  }, [ready, signedIn, me, router]);

  // On phones the menu is one horizontally scrolling row: keep the current section in view.
  useEffect(() => {
    const nav = document.querySelector<HTMLElement>(".sidebar nav");
    const active = nav?.querySelector<HTMLElement>("a.nav.active");
    if (nav && active && nav.scrollWidth > nav.clientWidth) nav.scrollLeft = active.offsetLeft - (nav.clientWidth - active.offsetWidth) / 2;
  }, [path, ready]);

  if (!ready || !me || me.userType !== "TenantUser") return <div className="narrow"><Loading loading /></div>;

  const menu = menuFor(me);
  return (
    <div className="app">
      <aside className="sidebar">
        <div className="staff-brand-block"><Link href="/dashboard" className="brand staff-brand"><BrandLogo size="md" /></Link><div className="staff-tenant-label"><span>{me.tenantName ?? t("Back office")}</span><small>{t("Store workspace")}</small></div></div>
        <nav aria-label={t("Back office")}>
          {menu.map((i, idx) => (
            <div key={i.href}>
              {i.group && i.group !== menu[idx - 1]?.group && <div className="nav-group">{t(i.group)}</div>}
              <Link href={i.href} className={`nav${path === i.href || (i.href !== "/dashboard" && path.startsWith(i.href + "/")) ? " active" : ""}`}>{t(i.text)}</Link>
            </div>
          ))}
        </nav>
        <div className="who stack">
          <ThemeToggle />
          {me.tenantStatus && me.tenantStatus.toLowerCase() !== "active" && <span className="badge warn">{me.tenantStatus}</span>}
          {me.tenantSlug && <div><Link href={`/s/${me.tenantSlug}`} target="_blank">{t("View storefront")}</Link></div>}
          <div className="muted small" style={{ wordBreak: "break-all" }}>{me.email}</div>
          <button className="secondary small" onClick={async () => { const back = loginPath(); await logout("staff"); router.replace(back); }}>{t("Sign out")}</button>
        </div>
      </aside>
      <main className="content">
        <VerifyBanner me={me} scope="staff" />
        {me.tenantStatus?.toLowerCase() === "suspended" && (
          <div className="alert warn">{t("This store is suspended. Customers cannot browse or buy until the platform reactivates it. Contact platform support.")}</div>
        )}
        {(() => {
          const section = sectionFor(path);
          if (section && section.perm !== "" && !can(me, section.perm))
            return (
              <div className="card stack">
                <h1>{t("No access")}</h1>
                <p className="muted">{t("Your role does not include this section. Ask the store owner to change your role if you need it.")}</p>
              </div>
            );
          return children(me);
        })()}
      </main>
    </div>
  );
}
