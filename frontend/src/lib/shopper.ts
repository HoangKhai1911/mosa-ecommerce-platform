import { getTokens, logout, post, setTokens, type Scope } from "@/lib/api";
import type { CustomerAuth } from "@/lib/types";

/** Marketplace sign-in is one account; each store needs its own token, created the first time the shopper opens it. */
export async function joinStore(slug: string): Promise<boolean> {
  if (getTokens(`shop:${slug}`)) return true;
  if (!getTokens("shopper")) return false;
  const r = await post<CustomerAuth>("shopper", `/market/join/${slug}`);
  setTokens(`shop:${slug}`, { accessToken: r.accessToken, refreshToken: r.refreshToken });
  return true;
}

/** The store a same-site `next` path points into, if any (so its token exists before the page loads). */
export const storeOf = (path: string) => /^\/s\/([a-z0-9-]+)(\/|$)/.exec(path)?.[1] ?? null;

/** Signs the shopper out of the marketplace and of every store they opened. */
export async function logoutShopper() {
  const shops: Scope[] = [];
  try {
    for (let i = 0; i < window.localStorage.length; i++) {
      const k = window.localStorage.key(i) ?? "";
      if (k.startsWith("ecom.session.shop:")) shops.push(k.slice("ecom.session.".length) as Scope);
    }
  } catch { /* storage blocked: nothing to clear */ }
  for (const s of shops) await logout(s);
  await logout("shopper");
}
