/**
 * Keeps a page's search and filters in the address bar (?q=shirt&category=tops&page=2), so a refresh or a shared link
 * shows the same list. Only touches the query string; the page itself is not reloaded.
 */
export function readParams(): URLSearchParams {
  return typeof window === "undefined" ? new URLSearchParams() : new URLSearchParams(window.location.search);
}

export function writeParams(values: Record<string, string | number | null | undefined>) {
  if (typeof window === "undefined") return;
  const sp = new URLSearchParams(window.location.search);
  for (const [key, value] of Object.entries(values)) {
    const empty = value === null || value === undefined || value === "" || (key === "page" && Number(value) <= 1);
    if (empty) sp.delete(key); else sp.set(key, String(value));
  }
  const query = sp.toString();
  try {
    window.history.replaceState(window.history.state, "", `${window.location.pathname}${query ? `?${query}` : ""}${window.location.hash}`);
  } catch { /* the address bar just stays as it is */ }
}

export const pageParam = (sp: URLSearchParams) => Math.max(1, Math.floor(Number(sp.get("page"))) || 1);
