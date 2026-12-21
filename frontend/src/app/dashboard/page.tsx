"use client";
import { useLanguage } from "@/lib/i18n";
import Link from "next/link";
import { get, qs } from "@/lib/api";
import { useLoad, can } from "@/lib/hooks";
import { vnd, num } from "@/lib/format";
import { getLocale } from "@/lib/locale";
import { useStaff } from "@/components/MeContext";
import { KIND_LABEL } from "@/lib/proposals";
import type { Page, OrderRow, Payment, TenantMe, SalesReport, KybDoc, StaffMember, ChangeRow } from "@/lib/types";
import { Alert, ErrorText, StatusBadge } from "@/components/ui";

const ymd = (d: Date) => `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, "0")}-${String(d.getDate()).padStart(2, "0")}`;
const soft = <T,>(p: Promise<T>) => p.catch(() => null);
const shortDay = (s: string) => new Date(`${s}T00:00:00`).toLocaleDateString(getLocale(), { weekday: "short" });

type Step = { done: boolean; title: string; text: string; href: string; action: string };

export default function Overview() {
  const { t } = useLanguage();
  const me = useStaff();
  const tenant = useLoad(() => soft(get<TenantMe>("staff", "/tenant/me")), []); // staff without company.read get 403: fall back to the session values
  const pending = useLoad(async () => (can(me, "order.read") ? (await get<Page<OrderRow>>("staff", "/orders?status=pending&pageSize=1")).total : null), []);
  const attention = useLoad(async () => (can(me, "payment.read") ? (await get<Page<Payment>>("staff", "/payments?needsAttention=true&pageSize=1")).total : null), []);
  const products = useLoad(async () => (can(me, "product.read") ? (await soft(get<Page<unknown>>("staff", "/catalog/products?pageSize=1")))?.total ?? null : null), []);
  const approver = can(me, "change.approve");
  const waiting = useLoad(async () => (can(me, "change.approve|change.request") ? soft(get<Page<ChangeRow>>("staff", `/changes${qs({ status: "pending", pageSize: 5 })}`)) : null), []);
  const week = useLoad(async () => {
    if (!can(me, "report.read")) return null;
    const t = new Date();
    return soft(get<SalesReport>("staff", `/reports/sales?from=${ymd(new Date(t.getFullYear(), t.getMonth(), t.getDate() - 6))}&to=${ymd(t)}`));
  }, []);
  const docs = useLoad(async () => (can(me, "company.read") ? (await soft(get<KybDoc[]>("staff", "/tenant/kyb")))?.length ?? null : null), []);
  const staff = useLoad(async () => (can(me, "staff.manage") ? (await soft(get<StaffMember[]>("staff", "/staff")))?.length ?? null : null), []);

  const status = tenant.data?.status ?? me.tenantStatus ?? "";
  const lower = status.toLowerCase();
  const steps: Step[] = [];
  if (docs.data !== null) steps.push({ done: docs.data > 0, title: "Complete business verification", text: "Submit your documents so the platform can verify your store information.", href: "/dashboard/verification", action: "Upload documents" });
  if (products.data !== null) steps.push({ done: products.data > 0, title: "Add your first product", text: "Create a product or import your catalog from a data file.", href: products.data > 0 ? "/dashboard/products" : "/dashboard/data", action: products.data > 0 ? "View products" : "Import catalog" });
  if (staff.data !== null) steps.push({ done: staff.data > 1, title: "Invite your team", text: "Assign appropriate permissions to the staff who help run your store.", href: "/dashboard/staff", action: "Manage staff" });
  const open = steps.filter((step) => !step.done);
  const daily = week.data?.daily ?? [];
  const maxRevenue = Math.max(1, ...daily.map((d) => d.revenueVnd));
  const setupDone = steps.length - open.length;
  const setupPercent = steps.length ? Math.round((setupDone / steps.length) * 100) : 100;

  return (
    <div className="dashboard-overview">
      <div className="overview-welcome">
        <div><span className="detail-kicker"><span className="detail-kicker-dot" /> {t("YOUR BUSINESS WORKSPACE")}</span><h2>{t("Welcome back")}{me.email ? ", " + me.email.split("@")[0] : t("")}{t("!")}</h2><p>{t("Monitor activity and manage your store from one place.")}</p>
          <div className="overview-store-meta"><StatusBadge status={lower || "pending"} /><span>{tenant.data?.name ?? me.tenantName ?? t("Store")}</span>{me.tenantSlug && <Link href={`/s/${me.tenantSlug}`} target="_blank">{t("View storefront ↗")}</Link>}</div>
        </div>
        {can(me, "product.write") && <Link className="btn accent overview-add-product" href="/dashboard/products">{t("＋ Add product")}</Link>}
      </div>
      <ErrorText error={tenant.error} />
      {lower === "suspended" && <Alert kind="warn">{t("This store is suspended. Customers cannot view or purchase products until the platform reactivates it.")}</Alert>}

      <section className="overview-kpis">
        {week.data && <div className="overview-kpi-card kpi-revenue"><span className="overview-kpi-icon">{t("₫")}</span><span className="overview-kpi-label">{t("Revenue (7 days)")}</span><strong>{vnd(week.data.revenueVnd)}</strong><small>{t("Latest available report data")}</small></div>}
        {week.data && <div className="overview-kpi-card kpi-orders"><span className="overview-kpi-icon">{t("▤")}</span><span className="overview-kpi-label">{t("Orders (7 days)")}</span><strong>{num(week.data.orders)}</strong><small>{t("Recorded orders")}</small></div>}
        {pending.data !== null && <Link href="/dashboard/orders" className="overview-kpi-card kpi-pending"><span className="overview-kpi-icon">{t("◷")}</span><span className="overview-kpi-label">{t("Pending orders")}</span><strong>{num(pending.data)}</strong><small>{t("View order list")}{" "}<span>{t("→")}</span></small></Link>}
        {attention.data !== null && <Link href="/dashboard/payments" className="overview-kpi-card kpi-attention"><span className="overview-kpi-icon">{t("!")}</span><span className="overview-kpi-label">{t("Payments requiring attention")}</span><strong>{num(attention.data)}</strong><small>{t("Review transactions")}{" "}<span>{t("→")}</span></small></Link>}
        {waiting.data && <Link href="/dashboard/approvals" className="overview-kpi-card kpi-attention"><span className="overview-kpi-icon">{t("✓")}</span><span className="overview-kpi-label">{approver ? t("Proposals to review") : t("My proposals waiting")}</span><strong>{num(waiting.data.total)}</strong><small>{approver ? t("Review proposals") : t("View my proposals")}{" "}<span>{t("→")}</span></small></Link>}
        {products.data !== null && <Link href="/dashboard/products" className="overview-kpi-card kpi-products"><span className="overview-kpi-icon">{t("◇")}</span><span className="overview-kpi-label">{t("Products")}</span><strong>{num(products.data)}</strong><small>{t("Manage catalog")}{" "}<span>{t("→")}</span></small></Link>}
      </section>

      {approver && waiting.data && waiting.data.items.length > 0 && <section className="overview-panel overview-approvals" data-testid="overview-approvals">
        <div className="overview-panel-heading"><div><span className="detail-kicker">{t("NEEDS YOUR DECISION")}</span><h2>{t("Proposals waiting for you")}</h2><p className="muted small">{t("Your team proposed these changes. Nothing changes until you approve.")}</p></div><Link href="/dashboard/approvals">{t("Review all →")}</Link></div>
        <div className="top-product-list">{waiting.data.items.map((r, index) => <Link href="/dashboard/approvals" className="top-product-row" key={r.id}><span className="top-product-rank">{index + 1}</span><span className="top-product-name">{r.title}</span><span className="top-product-qty">{t(KIND_LABEL[r.kind] ?? r.kind)}</span><strong>{r.requestedBy.split("@")[0]}</strong></Link>)}</div>
      </section>}

      <div className="overview-content-grid">
        {week.data && <section className="overview-panel overview-sales-panel">
          <div className="overview-panel-heading"><div><span className="detail-kicker">{t("BUSINESS PERFORMANCE")}</span><h2>{t("Weekly revenue")}</h2><p className="muted small">{t("Daily revenue breakdown.")}</p></div><span className="overview-period">{t("Last 7 days")}</span></div>
          {daily.length > 0 ? <div className="overview-chart" role="img" aria-label={t("Revenue chart for the last 7 days")}>
            {daily.map((point) => {
              const height = point.revenueVnd > 0 ? Math.max(5, (point.revenueVnd / maxRevenue) * 100) : 3;
              return <div className="overview-chart-column" key={point.date}><div className="overview-chart-value">{point.revenueVnd > 0 ? vnd(point.revenueVnd) : t("0 ₫")}</div><div className="overview-chart-track"><span style={{ height: `${height}%` }} /></div><small>{shortDay(point.date)}</small></div>;
            })}
          </div> : <div className="overview-chart-empty">{t("No revenue data is available for this period.")}</div>}
          <div className="overview-sales-foot"><div><small>{t("Average order value")}</small><strong>{vnd(week.data.averageOrderVnd)}</strong></div><div><small>{t("New customers")}</small><strong>{num(week.data.newCustomers)}</strong></div><Link href="/dashboard/reports">{t("View detailed report →")}</Link></div>
        </section>}

        {open.length > 0 && <section className="overview-panel overview-setup-panel">
          <div className="overview-panel-heading"><div><span className="detail-kicker">{t("GET STARTED")}</span><h2>{t("Set up your store")}</h2><p className="muted small">{t("A few steps will help get your store ready for business.")}</p></div><strong className="setup-percent">{setupPercent}{t("%")}</strong></div>
          <div className="setup-progress"><span style={{ width: `${setupPercent}%` }} /></div>
          <div className="setup-steps">{steps.map((step, index) => <div key={step.title} className={`setup-step ${step.done ? "done" : ""}`}><span className="setup-step-check">{step.done ? t("✓") : index + 1}</span><div className="setup-step-copy"><strong>{t(step.title)}</strong><small>{t(step.text)}</small></div>{!step.done && <Link href={step.href}>{t(step.action)} {t("→")}</Link>}</div>)}</div>
        </section>}

        {week.data && week.data.topProducts.length > 0 && <section className="overview-panel overview-top-products">
          <div className="overview-panel-heading"><div><span className="detail-kicker">{t("FEATURED PRODUCTS")}</span><h2>{t("Best-selling products")}</h2></div><Link href="/dashboard/reports">{t("Reports →")}</Link></div>
          <div className="top-product-list">{week.data.topProducts.slice(0, 5).map((item, index) => <div className="top-product-row" key={`${item.name}-${index}`}><span className="top-product-rank">{index + 1}</span><span className="top-product-name">{item.name}</span><span className="top-product-qty">{num(item.quantity)} {t("sold")}</span><strong>{vnd(item.revenueVnd)}</strong></div>)}</div>
        </section>}
      </div>
    </div>
  );
}
