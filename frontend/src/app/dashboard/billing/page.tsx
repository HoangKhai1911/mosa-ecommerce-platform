"use client";
import { useLanguage } from "@/lib/i18n";
import { useState } from "react";
import { get, post } from "@/lib/api";
import { dt, label, num, vnd } from "@/lib/format";
import { can, useLoad } from "@/lib/hooks";
import { useStaff } from "@/components/MeContext";
import type { BillingView, PlanRow } from "@/lib/types";
import { Alert, ErrorText, Loading, StatusBadge } from "@/components/ui";

const lc = (s: string) => s.charAt(0).toLowerCase() + s.slice(1);

function Meter({ used, limit }: { used: number; limit: number }) {
  const { t } = useLanguage();
  const pct = limit <= 0 ? 100 : Math.min(100, Math.round((used / limit) * 100));
  return (
    <div>
      <div className="meter"><span style={{ width: `${pct}%` }} /></div>
      <div className="muted small">{num(used)} {t("of")}{" "}{num(limit)}</div>
    </div>
  );
}

export default function BillingPage() {
  const { t } = useLanguage();
  const me = useStaff();
  const billing = useLoad(() => get<BillingView>("staff", "/billing"), []);
  const plans = useLoad(() => get<PlanRow[]>("staff", "/billing/plans"), []);
  const [err, setErr] = useState<string | null>(null);
  const [msg, setMsg] = useState<string | null>(null);
  const writable = can(me, "company.write");
  const b = billing.data;

  async function choose(p: PlanRow) {
    setErr(null); setMsg(null);
    try {
      await post("staff", "/billing/change-plan", { planCode: p.code });
      setMsg(p.priceVnd === 0 ? `You are now on the ${p.name} plan.` : `An invoice for ${p.name} was created. Pay it by bank transfer; the plan switches once the platform confirms the payment.`);
      await billing.reload();
    } catch (e) { setErr(e instanceof Error ? e.message : "Could not change the plan"); }
  }

  const open = b?.invoices.find((i) => i.status === "Open");
  const onTrial = !!b?.subscription && lc(b.subscription.status) === "trialing" && /^trial/i.test(b.subscription.planName);
  return (
    <div className="stack">
      <h1>{t("Plan & billing")}</h1>
      <ErrorText error={billing.error ?? plans.error ?? err} />
      {msg && <Alert kind="ok">{msg}</Alert>}
      <Loading loading={billing.loading && !b} />
      {b && (
        <>
          {b.subscription?.expired && <Alert kind="warn">{t("Your subscription period ended on")}{" "}{dt(b.subscription.periodEnd)}{t(". Renew your plan to keep your store in good standing.")}</Alert>}
          <div className="card stack">
            <h2>{t("Current plan")}</h2>
            {b.subscription ? (
              <div className="row between">
                <div>
                  {/* "Trial" + "Trialing" says the same thing twice, so the badge is only shown when it adds something. */}
                  <strong style={{ fontSize: 20 }}>{b.subscription.planName}</strong>{" "}{!onTrial && <StatusBadge status={lc(b.subscription.status)} />}
                  <div className="muted small">{onTrial ? t("Trial ends") : t("Paid until")}{" "}{dt(b.subscription.periodEnd)} {t("(")}{b.subscription.daysLeft} {t("days left)")}</div>
                </div>
              </div>
            ) : <p className="muted">{t("No plan yet. Choose one below.")}</p>}
            {b.quotas && (
              <div className="grid">
                <div><div className="muted small">{t("Products")}</div><Meter used={b.usage.products} limit={b.quotas.products} /></div>
                <div><div className="muted small">{t("Staff accounts")}</div><Meter used={b.usage.staff} limit={b.quotas.staff} /></div>
              </div>
            )}
          </div>

          {open && <Alert kind="info">{t("Invoice of")}{" "}{vnd(open.amountVnd)} {t("for the")}{" "}{open.planName} {t("plan is waiting for payment (due")}{" "}{dt(open.dueAt)}{t("). Transfer the amount and tell the platform; they will confirm it here.")}</Alert>}

          <div className="card stack">
            <h2>{t("Choose a plan")}</h2>
            <div className="grid">
              {(plans.data ?? []).map((p) => {
                const current = b.subscription?.planCode === p.code;
                return (
                  <div key={p.id} className="card stack">
                    <strong>{p.name}</strong>
                    <div className="kpi">{p.priceVnd === 0 ? t("Free") : vnd(p.priceVnd)}</div>
                    <div className="muted small">{p.priceVnd === 0 ? t("") : t("per 30 days")}</div>
                    <ul className="small" style={{ margin: 0, paddingLeft: 18 }}>
                      <li>{num(p.quotas.products)} {t("products")}</li>
                      <li>{num(p.quotas.staff)} {t("staff accounts")}</li>
                      <li>{num(p.quotas.aiTokensPerMonth)} {t("AI tokens / month")}</li>
                      <li>{p.quotas.loyaltyTiers} {t("VIP tiers")}</li>
                    </ul>
                    {writable && (
                      <button className={current && p.priceVnd === 0 ? "secondary" : ""} disabled={(current && p.priceVnd === 0) || !!open}
                        onClick={() => void choose(p)}>
                        {current ? (p.priceVnd === 0 ? t("Current plan") : t("Renew")) : p.priceVnd === 0 ? t("Switch") : t("Choose")}
                      </button>
                    )}
                  </div>
                );
              })}
            </div>
          </div>

          <div className="card stack">
            <h2>{t("Invoices")}</h2>
            {b.invoices.length === 0 ? <p className="muted">{t("No invoices yet.")}</p> : (
              <div className="tablewrap"><table>
                <thead><tr><th>{t("Created")}</th><th>{t("Plan")}</th><th className="right">{t("Amount")}</th><th>{t("Status")}</th><th>{t("Paid")}</th></tr></thead>
                <tbody>{b.invoices.map((i) => (
                  <tr key={i.id}><td>{dt(i.createdAt)}</td><td>{i.planName}</td><td className="right">{vnd(i.amountVnd)}</td><td><StatusBadge status={lc(i.status)} /></td><td>{dt(i.paidAt)}</td></tr>
                ))}</tbody>
              </table></div>
            )}
            <p className="muted small">{t("Invoice status:")}{" "}{label(t("open"))} {t("means waiting for your transfer; the platform marks it paid after receiving the money.")}</p>
          </div>
        </>
      )}
    </div>
  );
}
