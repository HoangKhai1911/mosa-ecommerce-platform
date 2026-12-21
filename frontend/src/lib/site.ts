/** Where the seller (business) site lives. Empty means the same origin, which is how local development runs. */
export const BUSINESS_URL = (process.env.NEXT_PUBLIC_BUSINESS_URL ?? "").replace(/\/$/, "");
export const sellerLogin = `${BUSINESS_URL}/business/login`;
