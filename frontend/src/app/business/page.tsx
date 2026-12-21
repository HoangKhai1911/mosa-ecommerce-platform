"use client";
import { LanguageToggle } from "@/components/LanguageToggle";
import { BrandLogo } from "@/components/BrandLogo";
import { useLanguage } from "@/lib/i18n";
import { ThemeToggle } from "@/components/ThemeToggle";
import Link from "next/link";
import { useState } from "react";
import { pubPost } from "@/lib/api";
import { Alert, ErrorText, Field } from "@/components/ui";

// Business site front door: leave an email, receive the registration link.
export default function BusinessHome() {
  const { t } = useLanguage();
  const [email, setEmail] = useState("");
  const [sent, setSent] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit() {
    setBusy(true);
    setError(null);
    try {
      await pubPost("/business/start", { email });
      setSent(email);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Could not send the link");
    } finally {
      setBusy(false);
    }
  }

  return (
    <>
      <header className="topbar">
        <div className="wrap">
          <span className="brand"><BrandLogo size="sm" variant="inverse" /><span>{t("MOSA for business")}</span></span>
          <nav className="row"><LanguageToggle /><ThemeToggle /><Link href="/business/login">{t("Seller Centre")}</Link></nav>
        </div>
      </header>
      <main className="landing">
        <section className="landing-hero">
          <h1>{t("Sell on MOSA")}</h1>
          <p>{t("Enter your business email. We send you a link to finish registration, and your store opens as soon as you submit your details. You then add your own staff accounts.")}</p>
          {sent ? (
            <div className="stack" style={{ marginTop: 28, maxWidth: 560 }}>
              <Alert kind="ok">{t("We sent a registration link to")}{" "}{sent}{t(". It works once and expires in 48 hours. Check your spam folder if you do not see it.")}</Alert>
              <button className="secondary" style={{ width: "fit-content" }} onClick={() => setSent(null)}>{t("Use a different email")}</button>
            </div>
          ) : (
            <form className="stack" style={{ marginTop: 28, maxWidth: 560 }} onSubmit={(e) => { e.preventDefault(); void submit(); }}>
              <ErrorText error={error} />
              <Field name={t("Business email")}>
                <input type="email" required value={email} onChange={(e) => setEmail(e.target.value.trim())} placeholder={t("owner@yourcompany.vn")} style={{ padding: "13px 14px", fontSize: "1.05rem" }} />
              </Field>
              <button className="accent" disabled={busy || !email} style={{ padding: "12px 24px", width: "fit-content" }}>{busy ? t("Sending…") : t("Send link")}</button>
            </form>
          )}
        </section>
        <section className="features" aria-label={t("How it works")}>
          <div><h3>{t("Confirm your email")}</h3><p>{t("The link we send proves the address is yours. No waiting for approval.")}</p></div>
          <div><h3>{t("Register your business")}</h3><p>{t("Tax code, store address and a password. Upload your documents afterwards.")}</p></div>
          <div><h3>{t("Add your team")}</h3><p>{t("Create staff accounts with a temporary password and the access each person needs.")}</p></div>
        </section>
      </main>
    </>
  );
}
