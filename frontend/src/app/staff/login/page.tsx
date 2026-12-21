"use client";
import { useLanguage } from "@/lib/i18n";
import { useRouter } from "next/navigation";
import { useEffect } from "react";

// Staff now sign in on the shared page.
export default function Page() {
  const { t } = useLanguage();
  const router = useRouter();
  useEffect(() => { router.replace("/login?tab=staff"); }, [router]);
  return null;
}
