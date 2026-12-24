import { getTokens, type Scope } from "@/lib/api";

/** What somebody who is not signed in is called here. A signed-in shopper is told apart by their user id instead. */
export const GUEST = "guest";

/** The user id inside a sign-in token (its "sub" claim), or null when the token cannot be read. */
export function subjectOf(accessToken: string): string | null {
  try {
    const body = accessToken.split(".")[1];
    if (!body) return null;
    const base64 = body.replace(/-/g, "+").replace(/_/g, "/");
    const json = window.atob(base64 + "=".repeat((4 - (base64.length % 4)) % 4));
    const sub = (JSON.parse(json) as { sub?: unknown }).sub;
    return typeof sub === "string" && sub.length > 0 ? sub : null;
  } catch {
    return null;
  }
}

/**
 * Who is using this browser for a scope right now: the signed-in shopper (their user id) or GUEST.
 * The id only tells people apart, so that one person's chat is never shown to another; the server still checks the token itself.
 */
export function chatIdentity(scope: Scope): string {
  const tokens = getTokens(scope);
  if (!tokens) return GUEST;
  return subjectOf(tokens.accessToken) ?? "signed-in";
}
