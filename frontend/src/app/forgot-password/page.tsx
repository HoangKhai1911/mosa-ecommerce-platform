"use client";
import { useLanguage } from "@/lib/i18n";
import { ForgotPasswordForm } from "@/components/AuthForms";

export default function Page() {
  const { t } = useLanguage();
  return <ForgotPasswordForm />;
}
