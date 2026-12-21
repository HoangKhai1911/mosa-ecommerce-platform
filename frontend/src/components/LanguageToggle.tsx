"use client";
import { useLanguage } from "@/lib/i18n";

/** Compact accessible language switch. The selected language is persisted across visits. */
export function LanguageToggle() {
  const { language, setLanguage } = useLanguage();
  return (
    <div className="language-switch" role="group" aria-label={language === "vi" ? "Ngôn ngữ" : "Language"}>
      <button type="button" className={language === "en" ? "active" : ""} aria-pressed={language === "en"} onClick={() => setLanguage("en")}>EN</button>
      <span aria-hidden="true">|</span>
      <button type="button" className={language === "vi" ? "active" : ""} aria-pressed={language === "vi"} onClick={() => setLanguage("vi")}>VI</button>
    </div>
  );
}
