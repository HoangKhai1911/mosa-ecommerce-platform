export type Portal = "business" | "staff" | "platform";

const KEY = "ecom-portal";

/** Remembers which sign-in page this browser used last, so a lost session returns to the right one. */
export function setPortal(p: Portal) {
  try { window.localStorage.setItem(KEY, p); } catch { /* storage blocked: fall back to the default */ }
}

export function getPortal(): Portal {
  try {
    const v = window.localStorage.getItem(KEY);
    if (v === "business" || v === "staff" || v === "platform") return v;
  } catch { /* storage blocked */ }
  return "business";
}

export const loginPath = (p: Portal = getPortal()) => (p === "business" ? "/business/login" : p === "staff" ? "/login?tab=staff" : "/platform/login");
