"use client";
import { useLanguage } from "@/lib/i18n";
import { VerifyEmailView } from "@/components/AuthForms";

export default function Page() {
  const { t } = useLanguage();
  return <VerifyEmailView homeHref="/" />;
}
