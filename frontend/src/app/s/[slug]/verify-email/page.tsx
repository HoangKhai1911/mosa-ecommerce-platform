"use client";
import { useLanguage } from "@/lib/i18n";
import { useParams } from "next/navigation";
import { VerifyEmailView } from "@/components/AuthForms";

export default function Page() {
  const { t } = useLanguage();
  const { slug } = useParams<{ slug: string }>();
  return <VerifyEmailView homeHref={`/s/${slug}`} />;
}
