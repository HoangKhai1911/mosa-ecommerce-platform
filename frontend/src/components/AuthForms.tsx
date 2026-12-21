"use client";
import { useLanguage } from "@/lib/i18n";
import { LanguageToggle } from "@/components/LanguageToggle";
import { BrandLogo } from "@/components/BrandLogo";
import Link from "next/link";
import { useEffect, useRef, useState } from "react";
import { get, post, pubPost, type Scope } from "@/lib/api";
import type { Me } from "@/lib/types";
import { Alert, ErrorText, Field } from "@/components/ui";

/** Request a reset link. `slug` is set for shoppers (their accounts are per store), empty for staff. */
export function ForgotPasswordForm({ slug }: { slug?: string }) {
  const { t } = useLanguage();
  const [email, setEmail] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [sent, setSent] = useState(false);
  const back = slug ? `/s/${slug}/login` : "/login";

  async function submit() {
    setBusy(true);
    setError(null);
    try {
      await pubPost(slug ? `/store/${slug}/auth/forgot-password` : "/auth/forgot-password", { email });
      setSent(true);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Could not send the request");
    } finally {
      setBusy(false);
    }
  }

  return (
    <div className="narrow">
      <div className="card stack">
        <div className="auth-brand-row"><Link href="/" className="auth-brand-link"><BrandLogo size="sm" /></Link><LanguageToggle /></div>
        <h1>{t("Forgot your password?")}</h1>
        {sent ? (
          <>
            <Alert kind="ok">{t("If an account exists for that email address, a reset link is on its way. The link works for one hour.")}</Alert>
            <Link href={back}>{t("Back to sign in")}</Link>
          </>
        ) : (
          <>
            <p className="muted small">{t("Enter your email address and we will send you a link to choose a new password.")}</p>
            <ErrorText error={error} />
            <form className="stack" onSubmit={(e) => { e.preventDefault(); void submit(); }}>
              <Field name={t("Email")}><input type="email" required autoComplete="username" value={email} onChange={(e) => setEmail(e.target.value)} /></Field>
              <button disabled={busy}>{busy ? t("Sending…") : t("Send reset link")}</button>
            </form>
            <p className="small"><Link href={back}>{t("Back to sign in")}</Link></p>
          </>
        )}
      </div>
    </div>
  );
}

/** Choose a new password using the token from the email link. */
export function ResetPasswordForm({ loginHref }: { loginHref: string }) {
  const { t } = useLanguage();
  const [token, setToken] = useState<string | null>(null);
  const [password, setPassword] = useState("");
  const [confirm, setConfirm] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [done, setDone] = useState(false);

  // Read only; React runs effects twice in dev, so nothing is consumed here.
  useEffect(() => { setToken(new URLSearchParams(window.location.search).get("token") ?? ""); }, []);

  async function submit() {
    setError(null);
    if (password !== confirm) { setError("The two passwords do not match"); return; }
    setBusy(true);
    try {
      await pubPost("/auth/reset-password", { token, password });
      window.history.replaceState(null, "", window.location.pathname);
      setDone(true);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Could not reset the password");
    } finally {
      setBusy(false);
    }
  }

  if (token === null) return <div className="narrow"><div className="card"><p className="muted">{t("Loading…")}</p></div></div>;
  return (
    <div className="narrow">
      <div className="card stack">
        <div className="auth-brand-row"><Link href="/" className="auth-brand-link"><BrandLogo size="sm" /></Link><LanguageToggle /></div>
        <h1>{t("Choose a new password")}</h1>
        {done ? (
          <>
            <Alert kind="ok">{t("Your password was changed. You were signed out everywhere, so please sign in again.")}</Alert>
            <Link href={loginHref}><button type="button">{t("Go to sign in")}</button></Link>
          </>
        ) : token === "" ? (
          <p>{t("This reset link is incomplete. Open the link from your email again, or")}{" "}<Link href={loginHref}>{t("request a new one")}</Link>{t(".")}</p>
        ) : (
          <>
            <ErrorText error={error} />
            <form className="stack" onSubmit={(e) => { e.preventDefault(); void submit(); }}>
              <Field name={t("New password (at least 12 characters)")}>
                <input type="password" autoComplete="new-password" required minLength={12} maxLength={128} value={password} onChange={(e) => setPassword(e.target.value)} />
              </Field>
              <Field name={t("Confirm new password")}>
                <input type="password" autoComplete="new-password" required maxLength={128} value={confirm} onChange={(e) => setConfirm(e.target.value)} />
              </Field>
              <button disabled={busy}>{busy ? t("Saving…") : t("Change password")}</button>
            </form>
          </>
        )}
      </div>
    </div>
  );
}

/** Soft reminder (never blocks anything) shown to signed-in users whose email is not verified yet. */
export function VerifyBanner({ me, scope }: { me: Me; scope: Scope }) {
  const { t } = useLanguage();
  const [state, setState] = useState<"idle" | "sending" | "sent" | "error">("idle");
  if (me.emailVerified !== false) return null;
  async function resend() {
    setState("sending");
    try { await post(scope, "/auth/resend-verification"); setState("sent"); } catch { setState("error"); }
  }
  return (
    <div className="alert warn">
      {t("Please verify your email address (")}{me.email}{t(").")}{" "}
      {state === "sent" ? t("A new link was sent. Check your inbox.")
        : state === "error" ? t("Could not send the link. Try again later.")
        : <button type="button" className="secondary small" disabled={state === "sending"} onClick={() => void resend()}>{state === "sending" ? t("Sending…") : t("Resend the link")}</button>}
    </div>
  );
}

/** Confirm the address using the token from the email link (once; guarded against the double effect in dev). */
export function VerifyEmailView({ homeHref }: { homeHref: string }) {
  const { t } = useLanguage();
  const started = useRef(false);
  const [status, setStatus] = useState<"working" | "ok" | "bad" | "missing">("working");
  const [message, setMessage] = useState("");
  useEffect(() => {
    if (started.current) return;
    started.current = true;
    const token = new URLSearchParams(window.location.search).get("token");
    if (!token) { setStatus("missing"); return; }
    pubPost("/auth/verify-email", { token })
      .then(() => { window.history.replaceState(null, "", window.location.pathname); setStatus("ok"); })
      .catch((e) => {
        // The server's wording for a bad token is for logs, not for people; a dead link just needs a new email.
        const m = e instanceof Error ? e.message : "";
        setMessage(/fetch|network|unreachable|timed? ?out/i.test(m) ? m : "This verification link is invalid or has expired. Sign in and use \"Resend the link\" to get a new one.");
        setStatus("bad");
      });
  }, []);
  return (
    <div className="narrow">
      <div className="card stack">
        <div className="auth-brand-row"><Link href="/" className="auth-brand-link"><BrandLogo size="sm" /></Link><LanguageToggle /></div>
        <h1>{t("Email verification")}</h1>
        {status === "working" && <p className="muted">{t("Verifying…")}</p>}
        {status === "ok" && <Alert kind="ok">{t("Your email address is verified. Thank you!")}</Alert>}
        {status === "bad" && <Alert kind="bad">{t(message)}</Alert>}
        {status === "missing" && <p>{t("This verification link is incomplete. Open the link from your email again.")}</p>}
        <Link href={homeHref}>{t("Continue")}</Link>
      </div>
    </div>
  );
}
