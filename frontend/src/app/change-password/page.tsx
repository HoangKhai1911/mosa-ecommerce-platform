"use client";
import { useLanguage } from "@/lib/i18n";
import { LanguageToggle } from "@/components/LanguageToggle";
import { BrandLogo } from "@/components/BrandLogo";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useEffect, useState } from "react";
import { get, post, setTokens } from "@/lib/api";
import { useMe } from "@/lib/hooks";
import { loginPath } from "@/lib/portal";
import type { Me } from "@/lib/types";
import { ErrorText, Field, Loading } from "@/components/ui";

/** Reached after signing in with a temporary password; also usable any time to change a password. */
export default function ChangePasswordPage() {
  const { t } = useLanguage();
  const router = useRouter();
  const { me, ready, signedIn } = useMe("staff");
  const [current, setCurrent] = useState("");
  const [next, setNext] = useState("");
  const [confirm, setConfirm] = useState("");
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => { if (ready && !signedIn) router.replace(loginPath()); }, [ready, signedIn, router]);

  async function submit() {
    setError(null);
    if (next !== confirm) { setError("The two new passwords do not match"); return; }
    setBusy(true);
    try {
      const r = await post<{ accessToken: string; refreshToken: string }>("staff", "/auth/change-password", { currentPassword: current, newPassword: next });
      setTokens("staff", r);
      const fresh = await get<Me>("staff", "/me");
      router.replace(fresh.userType === "PlatformAdmin" ? "/platform" : "/dashboard");
    } catch (e) {
      setError(e instanceof Error ? e.message : "Could not change the password");
    } finally {
      setBusy(false);
    }
  }

  if (!ready || !me) return <div className="narrow"><Loading loading /></div>;
  return (
    <div className="narrow">
      <div className="card stack">
        <div className="auth-brand-row"><Link href="/" className="auth-brand-link"><BrandLogo size="sm" /></Link><LanguageToggle /></div>
        <h1>{t("Choose your password")}</h1>
        {me.mustChangePassword && <p className="muted small">{t("Your account was created with a temporary password. Choose your own before you continue.")}</p>}
        <ErrorText error={error} />
        <form className="stack" onSubmit={(e) => { e.preventDefault(); void submit(); }}>
          <Field name={me.mustChangePassword ? "Temporary password" : "Current password"}><input type="password" autoComplete="current-password" required value={current} onChange={(e) => setCurrent(e.target.value)} /></Field>
          <Field name={t("New password (at least 12 characters)")}><input type="password" autoComplete="new-password" required minLength={12} maxLength={128} value={next} onChange={(e) => setNext(e.target.value)} /></Field>
          <Field name={t("Confirm new password")}><input type="password" autoComplete="new-password" required maxLength={128} value={confirm} onChange={(e) => setConfirm(e.target.value)} /></Field>
          <button disabled={busy}>{busy ? t("Saving…") : t("Save password")}</button>
        </form>
      </div>
    </div>
  );
}
