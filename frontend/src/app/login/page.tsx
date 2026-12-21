"use client";
import { useLanguage } from "@/lib/i18n";
import Link from "next/link";
import { useRouter, useSearchParams } from "next/navigation";
import { Suspense, useState } from "react";
import { pubPost, setTokens } from "@/lib/api";
import { nextPath } from "@/lib/nav";
import { joinStore, storeOf } from "@/lib/shopper";
import type { ShopperSession } from "@/lib/types";
import { ErrorText, Field, Loading } from "@/components/ui";
import { PortalLogin } from "@/components/Portals";
import { SiteHeader } from "@/components/SiteHeader";

function CustomerForm() {
  const { t } = useLanguage();
  const router = useRouter();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  async function submit() {
    setBusy(true);
    setError(null);
    try {
      const r = await pubPost<ShopperSession>("/market/login", { email, password });
      setTokens("shopper", { accessToken: r.accessToken, refreshToken: r.refreshToken });
      const next = nextPath("/");
      const slug = storeOf(next);
      if (slug) await joinStore(slug);
      router.replace(next);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Sign-in failed");
    } finally {
      setBusy(false);
    }
  }

  return (
    <form className="stack" onSubmit={(e) => { e.preventDefault(); void submit(); }}>
      <ErrorText error={error} />
      <Field name={t("Email")}><input type="email" required autoComplete="username" value={email} onChange={(e) => setEmail(e.target.value)} /></Field>
      <Field name={t("Password")}><input type="password" required autoComplete="current-password" value={password} onChange={(e) => setPassword(e.target.value)} /></Field>
      <button disabled={busy}>{busy ? t("Signing in…") : t("Sign in")}</button>
      <p className="small"><Link href="/forgot-password">{t("Forgot your password?")}</Link></p>
      <p className="small">{t("New here?")}{" "}<Link href="/register">{t("Register")}</Link></p>
    </form>
  );
}

function Tabs() {
  const { t } = useLanguage();
  const params = useSearchParams();
  const [tab, setTab] = useState<"customer" | "staff">(params.get("tab") === "staff" ? "staff" : "customer");
  return (
    <div className="narrow">
      <div className="card stack">
        <h1>{t("Sign in")}</h1>
        <div className="tabs" role="tablist">
          <button role="tab" aria-selected={tab === "customer"} className={tab === "customer" ? "on" : ""} onClick={() => setTab("customer")}>{t("Customer")}</button>
          <button role="tab" aria-selected={tab === "staff"} className={tab === "staff" ? "on" : ""} onClick={() => setTab("staff")}>{t("Staff")}</button>
        </div>
        {tab === "customer" ? <CustomerForm /> : <PortalLogin portal="staff" embedded />}
      </div>
    </div>
  );
}

// One sign-in page for shoppers and store staff. Staff accounts are created by the store owner, so there is no staff registration.
export default function LoginPage() {
  const { t } = useLanguage();
  return (
    <>
      <SiteHeader />
      <Suspense fallback={<div className="narrow"><Loading loading /></div>}><Tabs /></Suspense>
    </>
  );
}
