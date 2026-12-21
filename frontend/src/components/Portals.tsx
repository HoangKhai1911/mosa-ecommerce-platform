"use client";
import { LanguageToggle } from "@/components/LanguageToggle";
import { BrandLogo } from "@/components/BrandLogo";
import { useLanguage } from "@/lib/i18n";
import { ThemeToggle } from "@/components/ThemeToggle";
import Link from "next/link";
import { useRouter } from "next/navigation";
import { useState } from "react";
import { ApiError, get, pubPost, setTokens } from "@/lib/api";
import { setPortal, type Portal } from "@/lib/portal";
import type { LoginResult, Me, TenantSummary } from "@/lib/types";
import { ErrorText, Field } from "@/components/ui";

const COPY: Record<Portal, { title: string; intro: string }> = {
  business: { title: "Seller Centre", intro: "Sign in to manage your store, products, orders, staff and plan." },
  staff: { title: "Sign in", intro: "Team members use the account their store owner created." },
  platform: { title: "Platform admin", intro: "For platform administrators." },
};

/** One sign-in form for the three back-office portals. The server checks that the account fits the portal. */
export function PortalLogin({ portal, embedded = false }: { portal: Portal; embedded?: boolean }) {
  const { t } = useLanguage();
  const router = useRouter();
  const [email, setEmail] = useState("");
  const [password, setPassword] = useState("");
  const [choices, setChoices] = useState<TenantSummary[] | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const copy = COPY[portal];

  async function submit(tenantId?: string) {
    setBusy(true);
    setError(null);
    try {
      const r = await pubPost<LoginResult>("/auth/login", { email, password, portal, ...(tenantId ? { tenantId } : {}) });
      if (r.needsTenantSelection) { setChoices(r.tenants ?? []); return; }
      if (!r.accessToken || !r.refreshToken) throw new ApiError(500, "Unexpected sign-in response");
      setTokens("staff", { accessToken: r.accessToken, refreshToken: r.refreshToken });
      setPortal(portal);
      if (r.mustChangePassword) { router.replace("/change-password"); return; }
      const me = await get<Me>("staff", "/me");
      router.replace(me.userType === "PlatformAdmin" ? "/platform" : "/dashboard");
    } catch (e) {
      setError(e instanceof Error ? e.message : "Sign-in failed");
    } finally {
      setBusy(false);
    }
  }

  // A plain function (not a component) so the form keeps its identity and focus while typing.
  const shell = (children: React.ReactNode) =>
    embedded ? <div className="stack">{children}</div> : (
      <div className="narrow">
        <div className="card stack">
          <div className="row between"><Link href="/" className="brand"><BrandLogo size="sm" /></Link><LanguageToggle /><ThemeToggle /></div>
          <h1>{t(copy.title)}</h1>
          <p className="muted small">{t(copy.intro)}</p>
          {children}
        </div>
      </div>
    );

  return shell(
    <>
        <ErrorText error={error} />
        <form className="stack" onSubmit={(e) => { e.preventDefault(); void submit(); }}>
          <Field name={t("Email")}><input type="email" autoComplete="username" required value={email} onChange={(e) => setEmail(e.target.value)} /></Field>
          <Field name={t("Password")}><input type="password" autoComplete="current-password" required value={password} onChange={(e) => setPassword(e.target.value)} /></Field>
          <button disabled={busy}>{busy ? t("Signing in…") : t("Sign in")}</button>
        </form>
        {choices && (
          <div className="stack">
            <p>{t("Your account belongs to several stores. Choose one:")}</p>
            {choices.map((choice) => (
              <button key={choice.id} className="secondary" disabled={busy} onClick={() => void submit(choice.id)}>{choice.name} {t("(")}{choice.slug}{t(")")}</button>
            ))}
          </div>
        )}
        <p className="small"><Link href="/forgot-password">{t("Forgot your password?")}</Link></p>
        {portal === "business" && <p className="small">{t("New seller?")}{" "}<Link href="/business">{t("Sell on MOSA")}</Link>{t(".")}</p>}
    </>,
  );
}
