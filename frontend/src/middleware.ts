import { NextResponse, type NextRequest } from "next/server";

// One codebase, two sites. Set NEXT_PUBLIC_SITE at build time:
//   "public"   - shoppers and staff (blocks /business and /platform)
//   "business" - business owners and the platform admin (blocks the storefront; "/" shows the business page)
// Unset (local development): everything is reachable.
const SITE = process.env.NEXT_PUBLIC_SITE;

export function middleware(req: NextRequest) {
  const p = req.nextUrl.pathname;
  if (SITE === "public" && (p === "/business" || p.startsWith("/business/") || p.startsWith("/platform"))) {
    return NextResponse.redirect(new URL("/", req.url));
  }
  if (SITE === "business") {
    if (p === "/") return NextResponse.rewrite(new URL("/business", req.url));
    if (p.startsWith("/s/") || p.startsWith("/staff") || p === "/login" || p === "/register" || p.startsWith("/payment-result")) return NextResponse.redirect(new URL("/", req.url));
  }
  return NextResponse.next();
}

export const config = { matcher: ["/((?!_next|proxy-api|favicon.ico).*)"] };
