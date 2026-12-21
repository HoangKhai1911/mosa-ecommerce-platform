export type AppLanguage = "en" | "vi";
const STORAGE_KEY = "ecom-language";

/** Safe in both server and browser environments; SSR defaults to English. */
export function getCurrentLanguage(): AppLanguage {
  if (typeof window === "undefined") return "en";
  try { return window.localStorage.getItem(STORAGE_KEY) === "vi" ? "vi" : "en"; }
  catch { return "en"; }
}

export function getLocale(): string {
  return getCurrentLanguage() === "vi" ? "vi-VN" : "en-US";
}
