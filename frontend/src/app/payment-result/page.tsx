"use client";
import { LanguageToggle } from "@/components/LanguageToggle";
import { useLanguage } from "@/lib/i18n";
import Link from "next/link";
import { useEffect, useState } from "react";
import { Alert } from "@/components/ui";

/** Landing page of the payment gateways (the API redirects here). The status is advisory; the order page shows the truth. */
export default function PaymentResult() {
  const { t } = useLanguage();
  const [info, setInfo] = useState<{ order: string; status: string; shop: string | null } | null>(null);
  useEffect(() => {
    const p = new URLSearchParams(window.location.search);
    let shop: string | null = null;
    try { shop = window.localStorage.getItem("ecom.lastShop"); } catch { /* optional */ }
    setInfo({ order: p.get("order") ?? "", status: p.get("status") ?? "unverified", shop });
  }, []);
  if (!info) return null;
  return (
    <div className="narrow stack">
      <div className="card stack">
        <div className="row" style={{ justifyContent: "flex-end" }}><LanguageToggle /></div>
        <h1>{t("Payment result")}</h1>
        {!info.order && <Alert kind="warn">{t("There is no payment to show here. If you just paid, open your orders to see the latest status.")}</Alert>}
        {info.order && info.status === "paid" && <Alert kind="ok">{t("Payment received for order")}{" "}{info.order}{t(". Thank you!")}</Alert>}
        {info.order && info.status === "failed" && <Alert kind="bad">{t("The payment for order")}{" "}{info.order} {t("was not completed. You can try again from your order page while it is still reserved.")}</Alert>}
        {info.order && info.status !== "paid" && info.status !== "failed" && <Alert kind="warn">{t("We could not confirm the payment for order")}{" "}{info.order} {t("yet. Check your order in a minute: it updates as soon as the payment provider confirms.")}</Alert>}
        {info.shop ? <Link className="btn" href={`/s/${info.shop}/orders`}>{t("Go to my orders")}</Link> : <Link className="btn" href="/">{t("Back to start")}</Link>}
      </div>
    </div>
  );
}
