"use client";
import { useLanguage } from "@/lib/i18n";
import { ResetPasswordForm } from "@/components/AuthForms";

export default function Page() {
  const { t } = useLanguage();
  return <ResetPasswordForm loginHref="/login" />;
}
