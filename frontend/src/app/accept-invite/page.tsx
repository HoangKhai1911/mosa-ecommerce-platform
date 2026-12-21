"use client";
import { useLanguage } from "@/lib/i18n";
import { LanguageToggle } from "@/components/LanguageToggle";
import { BrandLogo } from "@/components/BrandLogo";
import Link from "next/link";
import { useEffect, useState } from "react";
import { pubPost } from "@/lib/api";
import { ErrorText, Field } from "@/components/ui";

export default function AcceptInvitePage() {
  const { t } = useLanguage();
  const [token, setToken] = useState<string | null>(null);
  const [password, setPassword] = useState("");
  const [confirm, setConfirm] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [done, setDone] = useState(false);

  // Read the token on the client so the page needs no Suspense boundary. (React runs effects twice in dev, so the address bar is only cleaned after success.)
  useEffect(() => {
    setToken(new URLSearchParams(window.location.search).get("token") ?? "");
  }, []);

  async function submit() {
    setError(null);
    if (password && password !== confirm) {
      setError("The two passwords do not match");
      return;
    }
    setBusy(true);
    try {
      await pubPost("/staff/invitations/accept", { token, ...(password ? { password } : {}) });
      window.history.replaceState(null, "", window.location.pathname);
      setDone(true);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Could not accept the invitation");
    } finally {
      setBusy(false);
    }
  }

  if (token === null) return <div className="narrow"><div className="card"><p className="muted">{t("Loading…")}</p></div></div>;

  return (
    <div className="narrow">
      <div className="card stack">
        <div className="auth-brand-row"><Link href="/" className="auth-brand-link"><BrandLogo size="sm" /></Link><LanguageToggle /></div>
        <h1>{t("Join the team")}</h1>
        {done ? (
          <>
            <p>{t("Invitation accepted. You can now sign in.")}</p>
            <Link href="/login?tab=staff"><button type="button">{t("Go to sign in")}</button></Link>
          </>
        ) : token === "" ? (
          <p>{t("This invitation link is incomplete. Open the link from your invitation email again.")}</p>
        ) : (
          <>
            <p className="muted small">
              {t("Choose a password to create your staff account. If you already have an account with this email address, leave both fields empty.")}{" "}</p>
            <ErrorText error={error} />
            <form className="stack" onSubmit={(e) => { e.preventDefault(); void submit(); }}>
              <Field name={t("Password (at least 12 characters)")}>
                <input type="password" autoComplete="new-password" minLength={12} maxLength={128} value={password} onChange={(e) => setPassword(e.target.value)} />
              </Field>
              <Field name={t("Confirm password")}>
                <input type="password" autoComplete="new-password" maxLength={128} value={confirm} onChange={(e) => setConfirm(e.target.value)} />
              </Field>
              <button disabled={busy}>{busy ? t("Joining…") : t("Accept invitation")}</button>
            </form>
          </>
        )}
      </div>
    </div>
  );
}
