"use client";
import { useLanguage } from "@/lib/i18n";
import { useParams, useRouter } from "next/navigation";
import { useEffect } from "react";

// Shoppers sign in once for the whole marketplace.
export default function Page() {
  const { t } = useLanguage();
  const { slug } = useParams<{ slug: string }>();
  const router = useRouter();
  useEffect(() => {
    const next = new URLSearchParams(window.location.search).get("next") ?? `/s/${slug}`;
    router.replace(`/login?next=${encodeURIComponent(next)}`);
  }, [router, slug]);
  return null;
}
