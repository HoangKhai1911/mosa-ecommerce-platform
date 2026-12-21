"use client";
import { useLanguage } from "@/lib/i18n";
import { useParams, useRouter } from "next/navigation";
import { useEffect } from "react";

export default function Page() {
  const { t } = useLanguage();
  const { slug } = useParams<{ slug: string }>();
  const router = useRouter();
  useEffect(() => { router.replace(`/register?next=${encodeURIComponent(`/s/${slug}`)}`); }, [router, slug]);
  return null;
}
