"use client";
import { useLanguage } from "@/lib/i18n";
import { useParams } from "next/navigation";
import { get, type Scope } from "@/lib/api";
import { dt, label, num, vnd } from "@/lib/format";
import { useLoad } from "@/lib/hooks";
import type { MyLoyalty } from "@/lib/types";
import { Alert, ErrorText, Loading } from "@/components/ui";

export default function AccountPage() {
  const { t } = useLanguage();
  const { slug } = useParams<{ slug: string }>();
  const scope: Scope = `shop:${slug}`;
  const { data: l, error, loading } = useLoad(() => get<MyLoyalty>(scope, "/my/loyalty"), [scope]);
  return (
    <div className="stack">
      <h1>{t("VIP & points")}</h1>
      <ErrorText error={error} />
      <Loading loading={loading && !l} />
      {l && !l.programEnabled && <Alert>{t("This store has no loyalty programme at the moment.")}</Alert>}
      {l && l.programEnabled && (
        <>
          <div className="grid">
            <div className="card"><div className="muted small">{t("Your tier")}</div><div className="kpi">{l.tierName ?? t("Member")}</div>
              <div className="small muted">
                {l.discountPercent > 0 ? t("{n}% off every order").replace("{n}", String(l.discountPercent)) : t("No tier discount yet")}
                {l.freeShipping ? t(" · free shipping") : ""}{l.pointsMultiplierPercent > 100 ? ` · ${t("{n}× points").replace("{n}", String(l.pointsMultiplierPercent / 100))}` : ""}
              </div></div>
            <div className="card"><div className="muted small">{t("Points balance")}</div><div className="kpi">{num(l.pointsBalance)}</div>
              <div className="small muted">{t("1 point =")}{" "}{vnd(l.pointValueVnd)}</div></div>
            <div className="card"><div className="muted small">{t("Lifetime spend")}</div><div className="kpi">{vnd(l.lifetimeSpendVnd)}</div>
              {l.nextTier && <div className="small muted">{vnd(l.nextTier.remainingSpendVnd)} {t("more to reach")}{" "}{l.nextTier.name}</div>}</div>
          </div>
          <h2>{t("History")}</h2>
          <div className="card tablewrap">
            {l.history.length === 0 ? <span className="muted">{t("No points activity yet. Points are credited when an order is delivered.")}</span> : (
              <table>
                <thead><tr><th>{t("Date")}</th><th>{t("Type")}</th><th>{t("Note")}</th><th className="right">{t("Points")}</th></tr></thead>
                <tbody>
                  {l.history.map((h) => (
                    <tr key={h.id}><td>{dt(h.createdAt)}</td><td>{t(label(h.kind))}</td><td>{h.note ?? t("")}</td>
                      <td className="right" style={{ color: h.points >= 0 ? "var(--ok)" : "var(--bad)" }}>{h.points > 0 ? t("+") : t("")}{num(h.points)}</td></tr>
                  ))}
                </tbody>
              </table>
            )}
          </div>
        </>
      )}
    </div>
  );
}
