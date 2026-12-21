import type { Metadata } from "next";
import { Be_Vietnam_Pro } from "next/font/google";
import type { ReactNode } from "react";
import "./globals.css";
import { THEME_INIT } from "@/components/ThemeToggle";
import { LanguageProvider } from "@/lib/i18n";
import { TitleSync } from "@/components/TitleSync";
import { GlobalChat } from "@/components/GlobalChat";

// Be Vietnam Pro provides a clean, readable typeface for the MOSA interface.
const font = Be_Vietnam_Pro({ subsets: ["latin", "vietnamese"], weight: ["400", "500", "600", "700"], variable: "--font-body", display: "swap" });

export const metadata: Metadata = {
  title: "MOSA | Multi-tenant Online Store Assistant",
  description: "MOSA is a multi-tenant online store assistant for discovering products, managing stores, and helping customers shop with confidence.",
  applicationName: "MOSA",
  icons: { icon: "/mosa-icon.svg", shortcut: "/mosa-icon.svg", apple: "/mosa-icon.svg" },
};

export default function RootLayout({ children }: { children: ReactNode }) {
  return (
    <html lang="en" className={font.variable} suppressHydrationWarning>
      <head><script dangerouslySetInnerHTML={{ __html: THEME_INIT }} /></head>
      <body><LanguageProvider><TitleSync />{children}<GlobalChat /></LanguageProvider></body>
    </html>
  );
}
