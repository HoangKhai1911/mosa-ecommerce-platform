"use client";
import { useLanguage } from "@/lib/i18n";
import type { ReactNode } from "react";
import { StaffShell } from "@/components/Staff";
import { MeContext } from "@/components/MeContext";

export default function DashboardLayout({ children }: { children: ReactNode }) {
  const { t } = useLanguage();
  return <StaffShell>{(me) => <MeContext.Provider value={me}>{children}</MeContext.Provider>}</StaffShell>;
}
