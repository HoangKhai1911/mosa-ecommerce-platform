"use client";
import { useLanguage } from "@/lib/i18n";
import { useParams } from "next/navigation";
import { ResetPasswordForm } from "@/components/AuthForms";

export default function Page() {
  const { t } = useLanguage();
  const { slug } = useParams<{ slug: string }>();
  return <ResetPasswordForm loginHref={`/s/${slug}/login`} />;
}
