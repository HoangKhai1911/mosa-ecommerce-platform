"use client";
import { useLanguage } from "@/lib/i18n";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { get, patch, post, setTokens } from "@/lib/api";
import { useSignedIn } from "@/lib/hooks";
import type { ShopperProfile } from "@/lib/types";
import { Alert, ErrorText, Field, Loading } from "@/components/ui";
import { SiteHeader } from "@/components/SiteHeader";

// Shopper profile shared by every store.
export default function AccountPage() {
  const { t } = useLanguage();
  const router = useRouter();
  const { signedIn, ready } = useSignedIn("shopper");
  const [me, setMe] = useState<ShopperProfile | null>(null);
  const [f, setF] = useState({ fullName: "", phone: "" });
  const [pw, setPw] = useState({ current: "", next: "" });
  const [error, setError] = useState<string | null>(null);
  const [pwError, setPwError] = useState<string | null>(null);
  const [msg, setMsg] = useState<string | null>(null);
  const [pwMsg, setPwMsg] = useState<string | null>(null);

  useEffect(() => {
    if (ready && !signedIn) router.replace("/login?next=/account");
  }, [ready, signedIn, router]);
  useEffect(() => {
    if (!ready || !signedIn) return;
    get<ShopperProfile>("shopper", "/market/me")
      .then((p) => { setMe(p); setF({ fullName: p.fullName, phone: p.phone ?? "" }); })
      .catch((e) => setError(e instanceof Error ? e.message : "Could not load your account"));
  }, [ready, signedIn]);

  async function save() {
    setError(null); setMsg(null);
    try {
      const p = await patch<ShopperProfile>("shopper", "/market/me", { fullName: f.fullName, ...(f.phone ? { phone: f.phone } : {}) });
      setMe(p);
      window.dispatchEvent(new Event("ecom-profile"));   // the header shows this name, so it refreshes it
      setMsg("Saved.");
    } catch (e) { setError(e instanceof Error ? e.message : "Could not save"); }
  }

  async function changePassword() {
    setPwError(null); setPwMsg(null);
    try {
      const t = await post<{ accessToken: string; refreshToken: string }>("shopper", "/auth/change-password", { currentPassword: pw.current, newPassword: pw.next });
      setTokens("shopper", t);
      setPw({ current: "", next: "" });
      setPwMsg("Password changed. Other devices are signed out.");
    } catch (e) { setPwError(e instanceof Error ? e.message : "Could not change the password"); }
  }

  return (
    <>
      <SiteHeader />
      <main className="wrap stack" style={{ maxWidth: 560 }}>
        <h1>{t("My account")}</h1>
        <ErrorText error={error} />
        {!me && !error && <Loading loading />}
        {me && (
          <>
            <form className="card stack" onSubmit={(e) => { e.preventDefault(); void save(); }}>
              <h2>{t("Profile")}</h2>
              <Field name={t("Email")}><input value={me.email} disabled /></Field>
              {!me.emailVerified && <Alert kind="warn">{t("Your email is not verified yet. Open the link we sent you when you registered.")}</Alert>}
              <Field name={t("Full name")}><input value={f.fullName} onChange={(e) => setF({ ...f, fullName: e.target.value })} /></Field>
              <Field name={t("Phone")}><input value={f.phone} onChange={(e) => setF({ ...f, phone: e.target.value })} placeholder={t("0901234567")} /></Field>
              {msg && <Alert kind="ok">{msg}</Alert>}
              <div><button type="submit">{t("Save changes")}</button></div>
            </form>
            <form className="card stack" onSubmit={(e) => { e.preventDefault(); void changePassword(); }}>
              <h2>{t("Password")}</h2>
              <ErrorText error={pwError} />
              <Field name={t("Current password")}><input type="password" autoComplete="current-password" value={pw.current} onChange={(e) => setPw({ ...pw, current: e.target.value })} /></Field>
              <Field name={t("New password (at least 12 characters)")}><input type="password" autoComplete="new-password" value={pw.next} onChange={(e) => setPw({ ...pw, next: e.target.value })} /></Field>
              {pwMsg && <Alert kind="ok">{pwMsg}</Alert>}
              <div><button type="submit" disabled={pw.next.length < 12 || !pw.current}>{t("Change password")}</button></div>
            </form>
          </>
        )}
      </main>
    </>
  );
}
