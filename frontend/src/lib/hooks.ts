"use client";
import { useCallback, useEffect, useRef, useState } from "react";
import { ApiError, getTokens, get, type Scope } from "./api";
import type { Me } from "./types";

/** Loads data once and on demand. Errors come back as text so pages can show them. */
export function useLoad<T>(fn: () => Promise<T>, deps: unknown[]) {
  const [data, setData] = useState<T | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const fnRef = useRef(fn);
  fnRef.current = fn;
  const reload = useCallback(async () => {
    setLoading(true);
    try {
      setData(await fnRef.current());
      setError(null);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Something went wrong");
    } finally {
      setLoading(false);
    }
  }, []);
  // eslint-disable-next-line react-hooks/exhaustive-deps
  useEffect(() => { void reload(); }, deps);
  return { data, error, loading, reload, setData };
}

/** Signed-in state of a scope. `ready` turns true after the first client-side check (avoids hydration mismatches). */
export function useSignedIn(scope: Scope) {
  const [signedIn, setSignedIn] = useState(false);
  const [ready, setReady] = useState(false);
  useEffect(() => {
    const check = () => { setSignedIn(getTokens(scope) !== null); setReady(true); };
    check();
    const on = () => check();
    window.addEventListener("ecom-session", on);
    window.addEventListener("storage", on);
    return () => { window.removeEventListener("ecom-session", on); window.removeEventListener("storage", on); };
  }, [scope]);
  return { signedIn, ready };
}

export function useMe(scope: Scope) {
  const { signedIn, ready } = useSignedIn(scope);
  const [me, setMe] = useState<Me | null>(null);
  const [checked, setChecked] = useState(false);
  useEffect(() => {
    if (!ready) return;
    if (!signedIn) { setMe(null); setChecked(true); return; }
    let live = true;
    get<Me>(scope, "/me")
      .then((m) => { if (live) setMe(m); })
      .catch((e) => { if (live && e instanceof ApiError && e.status === 401) setMe(null); })
      .finally(() => { if (live) setChecked(true); });
    return () => { live = false; };
  }, [scope, signedIn, ready]);
  return { me, ready: ready && checked, signedIn };
}

// The last name the header showed, so moving between pages does not flash the plain "Account" label again.
let shopperNameCache: string | null = null;

/**
 * The signed-in shopper's display name for the header: the full name from their profile, or the part of the
 * email before "@" when no name was saved. `null` while loading, when signed out, or if the profile cannot be
 * read (the header then falls back to the plain "Account" label). Saving the profile fires "ecom-profile" so
 * the header updates without a reload.
 */
export function useShopperName() {
  const { signedIn, ready } = useSignedIn("shopper");
  const [name, setName] = useState<string | null>(shopperNameCache);
  useEffect(() => {
    if (!ready) return;
    if (!signedIn) { shopperNameCache = null; setName(null); return; }
    let live = true;
    const load = () => {
      get<{ fullName?: string | null; email?: string | null }>("shopper", "/market/me")
        .then((p) => {
          const shown = (p.fullName ?? "").trim() || (p.email ?? "").split("@")[0].trim();
          shopperNameCache = shown || null;
          if (live) setName(shopperNameCache);
        })
        .catch(() => undefined);   // keep whatever is shown; the "Account" label is the fallback
    };
    load();
    window.addEventListener("ecom-profile", load);
    return () => { live = false; window.removeEventListener("ecom-profile", load); };
  }, [signedIn, ready]);
  return signedIn ? name : null;
}

/** True when the person holds the permission. "a|b" means any one of the two. */
export const can = (me: Me | null, perm: string) => !!me && perm.split("|").some((p) => me.permissions.includes(p));
