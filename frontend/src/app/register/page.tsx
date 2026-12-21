"use client";
import { useLanguage } from "@/lib/i18n";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useState } from "react";
import { pubPost, setTokens } from "@/lib/api";
import { nextPath } from "@/lib/nav";
import { joinStore, storeOf } from "@/lib/shopper";
import type { ShopperSession } from "@/lib/types";
import { ErrorText, Field } from "@/components/ui";
import { SiteHeader } from "@/components/SiteHeader";

// One shopper account for every store. Stores create their own customer record the first time you open them.
export default function RegisterPage() {
  const { t } = useLanguage();
  const router = useRouter();
  const [f, setF] = useState({ fullName: "", email: "", phone: "", password: "" });
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit() {
    setBusy(true);
    setError(null);
    try {
      const r = await pubPost<ShopperSession>("/market/register", {
        fullName: f.fullName, email: f.email, password: f.password, ...(f.phone ? { phone: f.phone } : {}),
      });
      setTokens("shopper", { accessToken: r.accessToken, refreshToken: r.refreshToken });
      const next = nextPath("/");
      const slug = storeOf(next);
      if (slug) await joinStore(slug);
      router.replace(next);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Registration failed");
    } finally {
      setBusy(false);
    }
  }

  return (
    <>
      <SiteHeader />
      <div className="narrow">
        <div className="card stack">
          <h1>{t("Register")}</h1>
          <ErrorText error={error} />
          <form className="stack" onSubmit={(e) => { e.preventDefault(); void submit(); }}>
            <Field name={t("Full name")}><input required autoComplete="name" value={f.fullName} onChange={(e) => setF({ ...f, fullName: e.target.value })} /></Field>
            <Field name={t("Email")}><input type="email" required autoComplete="username" value={f.email} onChange={(e) => setF({ ...f, email: e.target.value })} /></Field>
            <Field name={t("Phone (optional)")}><input autoComplete="tel" value={f.phone} onChange={(e) => setF({ ...f, phone: e.target.value })} placeholder={t("0901234567")} /></Field>
            <Field name={t("Password (12+ characters)")}><input type="password" minLength={12} required autoComplete="new-password" value={f.password} onChange={(e) => setF({ ...f, password: e.target.value })} /></Field>
            <button disabled={busy}>{busy ? t("Creating…") : t("Register")}</button>
          </form>
          <p className="small">{t("Already have an account?")}{" "}<Link href="/login">{t("Sign in")}</Link></p>
        </div>
      </div>
    </>
  );
}
