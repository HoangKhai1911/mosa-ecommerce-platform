"use client";
import { useLanguage } from "@/lib/i18n";
import { PortalLogin } from "@/components/Portals";

export default function Page() {
  const { t } = useLanguage();
  return <PortalLogin portal="platform" />;
}
