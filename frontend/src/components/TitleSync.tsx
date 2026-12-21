"use client";
import { useEffect, useState } from "react";
import { usePathname } from "next/navigation";
import { useLanguage } from "@/lib/i18n";

/** Browser-tab title per page ("Orders | MOSA"), in the chosen language. */
const TITLES: Array<[RegExp, string]> = [
  [/^\/dashboard\/?$/, "Overview"],
  [/^\/dashboard\/orders(\/|$)/, "Orders"],
  [/^\/dashboard\/products(\/|$)/, "Products"],
  [/^\/dashboard\/inventory/, "Inventory"],
  [/^\/dashboard\/locations/, "Branches & warehouses"],
  [/^\/dashboard\/coupons/, "Coupons"],
  [/^\/dashboard\/loyalty/, "VIP & points"],
  [/^\/dashboard\/payments/, "Payments & refunds"],
  [/^\/dashboard\/reports/, "Reports"],
  [/^\/dashboard\/delivery/, "Delivery times"],
  [/^\/dashboard\/complaints/, "Complaints"],
  [/^\/dashboard\/chat/, "Customer chat"],
  [/^\/dashboard\/assistant/, "AI assistant"],
  [/^\/dashboard\/data/, "Data export / import"],
  [/^\/dashboard\/staff/, "Staff & roles"],
  [/^\/dashboard\/audit/, "Audit log"],
  [/^\/dashboard\/billing/, "Plan & billing"],
  [/^\/dashboard\/settings/, "Store settings"],
  [/^\/dashboard\/verification/, "Business verification"],
  [/^\/platform\/login/, "Platform sign in"],
  [/^\/platform\/plans/, "Plans"],
  [/^\/platform/, "Platform admin"],
  [/^\/staff\/login/, "Staff sign in"],
  [/^\/business\/login/, "Seller sign in"],
  [/^\/business\/register/, "Open a store"],
  [/^\/business/, "Sell on MOSA"],
  [/^\/(s\/[^/]+\/)?login/, "Sign in"],
  [/^\/(s\/[^/]+\/)?register/, "Create account"],
  [/^\/(s\/[^/]+\/)?forgot-password/, "Forgot password"],
  [/^\/(s\/[^/]+\/)?reset-password/, "Reset password"],
  [/^\/(s\/[^/]+\/)?verify-email/, "Verify email"],
  [/^\/(s\/[^/]+\/)?account/, "My account"],
  [/^\/change-password/, "Change password"],
  [/^\/accept-invite/, "Accept invitation"],
  [/^\/payment-result/, "Payment result"],
  [/^\/s\/[^/]+\/cart/, "Cart"],
  [/^\/s\/[^/]+\/orders/, "My orders"],
  [/^\/s\/[^/]+\/p\//, "Product"],
  [/^\/s\/[^/]+\/?$/, "Store"],
];

// A page that knows its own name (a product, a store) can put it in the tab title with usePageTitle(name).
let override: string | null = null;
const listeners = new Set<() => void>();
const announce = () => listeners.forEach((l) => l());

export function usePageTitle(title?: string | null) {
  useEffect(() => {
    override = title ?? null;
    announce();
    return () => { override = null; announce(); };
  }, [title]);
}

export function TitleSync() {
  const { t } = useLanguage();
  const pathname = usePathname() ?? "/";
  const [, setTick] = useState(0);
  useEffect(() => {
    const listener = () => setTick((n) => n + 1);
    listeners.add(listener);
    return () => { listeners.delete(listener); };
  }, []);
  useEffect(() => {
    const hit = TITLES.find(([re]) => re.test(pathname));
    document.title = override ? `${override} | MOSA` : hit ? `${t(hit[1])} | MOSA` : t("MOSA | Multi-tenant Online Store Assistant");
  });
  return null;
}
