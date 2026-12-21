"use client";
import { usePathname } from "next/navigation";
import { useEffect, useState } from "react";
import { getTokens, pub } from "@/lib/api";
import type { ChatPublicStatus, MarketCard, Page } from "@/lib/types";
import { ChatWidget } from "@/components/ChatWidget";

/** Pages for staff and administrators: no customer chat there. */
const STAFF_AREAS = ["/dashboard", "/platform", "/business", "/staff", "/accept-invite"];

/** The assistant is on in every store; a store can be used if guests may write to it or the shopper is already signed in to that store. */
async function usable(slug: string): Promise<boolean> {
  try {
    const st = await pub<ChatPublicStatus>(`/store/${slug}/chat/status`);
    return st.allowAnonymous || Boolean(getTokens(`shop:${slug}`));
  } catch { return false; }
}

/** The store visited last if it can chat, otherwise the first store of the marketplace that shoppers can write to. */
async function pickStore(preferred: string | null): Promise<string | null> {
  if (preferred && await usable(preferred)) return preferred;
  try {
    const page = await pub<Page<MarketCard>>("/market/products?pageSize=24");
    const slugs = Array.from(new Set(page.items.map((p) => p.storeSlug))).slice(0, 8);
    const found = await Promise.all(slugs.map(async (s) => ((await usable(s)) ? s : null)));
    return found.find((s) => s !== null) ?? null;
  } catch { return null; }
}

let cache: { preferred: string | null; slug: string | null } | null = null;

/**
 * Shows the chat button at the bottom right of the pages that are outside a store (marketplace home, account, sign-in...), so that it
 * is on every page of the site like on a standard website. The pages of a store draw their own button (app/s/[slug]/layout.tsx).
 * Outside a store the assistant is the one of the store visited last, or else of the first store of the marketplace (every store has one).
 */
export function GlobalChat() {
  const path = usePathname() ?? "/";
  const [slug, setSlug] = useState<string | null>(null);
  const inStore = path === "/s" || path.startsWith("/s/");
  const staffArea = STAFF_AREAS.some((p) => path === p || path.startsWith(`${p}/`));
  const hidden = inStore || staffArea;
  useEffect(() => {
    if (hidden) return;
    let live = true;
    let preferred: string | null = null;
    try { preferred = window.localStorage.getItem("ecom.lastShop"); } catch { /* optional */ }
    if (cache && cache.preferred === preferred) { setSlug(cache.slug); return; }
    void pickStore(preferred).then((s) => { if (s) cache = { preferred, slug: s }; if (live) setSlug(s); });
    return () => { live = false; };
  }, [hidden, path]);
  if (hidden || !slug) return null;
  return <ChatWidget key={slug} slug={slug} />;
}
