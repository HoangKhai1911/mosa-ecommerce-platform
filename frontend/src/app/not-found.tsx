"use client";
import Link from "next/link";
import { LanguageToggle } from "@/components/LanguageToggle";
import { BrandLogo } from "@/components/BrandLogo";
import { useLanguage } from "@/lib/i18n";

/** Shown for any address that does not exist (the framework answers it with a real 404). */
export default function NotFound() {
  const { t } = useLanguage();
  return (
    <div className="narrow stack">
      <div className="card stack">
        <div className="row" style={{ justifyContent: "flex-end" }}><LanguageToggle /></div>
        <Link href="/" className="brand"><BrandLogo size="sm" /></Link>
        <h1>{t("Page not found")}</h1>
        <p className="muted">{t("The page you are looking for does not exist or has moved.")}</p>
        <div className="row">
          <Link className="btn" href="/">{t("Back to start")}</Link>
          <Link className="btn secondary" href="/login">{t("Sign in")}</Link>
        </div>
      </div>
    </div>
  );
}
