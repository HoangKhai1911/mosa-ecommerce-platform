/** The `next` query value if it is a same-site path, otherwise the fallback (prevents open redirects). */
export const nextPath = (fallback: string) => {
  if (typeof window === "undefined") return fallback;
  const n = new URLSearchParams(window.location.search).get("next");
  return n && n.startsWith("/") && !n.startsWith("//") ? n : fallback;
};
