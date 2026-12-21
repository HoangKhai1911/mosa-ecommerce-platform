"use client";
import { useLanguage } from "@/lib/i18n";
import { useEffect, useState } from "react";

type Theme = "light" | "dark";
const KEY = "ecom-theme";

function current(): Theme {
  const t = document.documentElement.dataset.theme;
  return t === "dark" ? "dark" : "light";
}

/** Switches between the light and dark look. The first visit follows the device setting; the choice is remembered. */
export function ThemeToggle() {
  const { t } = useLanguage();
  const [theme, setTheme] = useState<Theme | null>(null);
  useEffect(() => setTheme(current()), []);
  if (!theme) return <span className="theme-toggle" aria-hidden />;
  const next: Theme = theme === "dark" ? "light" : "dark";
  return (
    <button
      type="button"
      className="theme-toggle secondary"
      aria-label={`Switch to ${next === "dark" ? "dark" : "light"} mode`}
      title={`Switch to ${next === "dark" ? "dark" : "light"} mode`}
      onClick={() => {
        document.documentElement.dataset.theme = next;
        try { window.localStorage.setItem(KEY, next); } catch { /* storage blocked: the choice lasts for this page only */ }
        setTheme(next);
      }}
    >
      {theme === "dark" ? (
        <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" aria-hidden><circle cx="12" cy="12" r="4" /><path d="M12 2v2M12 20v2M4.9 4.9l1.4 1.4M17.7 17.7l1.4 1.4M2 12h2M20 12h2M4.9 19.1l1.4-1.4M17.7 6.3l1.4-1.4" /></svg>
      ) : (
        <svg width="18" height="18" viewBox="0 0 24 24" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" aria-hidden><path d="M21 12.8A9 9 0 1 1 11.2 3a7 7 0 0 0 9.8 9.8z" /></svg>
      )}
    </button>
  );
}

/** Runs before the page paints so a dark-mode visitor never sees a white flash. */
export const THEME_INIT = `(function(){try{var t=localStorage.getItem("${KEY}");if(t!=="light"&&t!=="dark"){t=window.matchMedia("(prefers-color-scheme: dark)").matches?"dark":"light"}document.documentElement.dataset.theme=t}catch(e){document.documentElement.dataset.theme="light"}})();`;
