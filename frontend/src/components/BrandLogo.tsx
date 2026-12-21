import { useId, type CSSProperties } from "react";

type BrandLogoProps = {
  size?: "xs" | "sm" | "md" | "lg";
  variant?: "default" | "inverse";
  tagline?: boolean;
  className?: string;
};

/** Shared MOSA identity: a store bag, the letter M, and a small assistant bubble. */
export function BrandLogo({
  size = "md",
  variant = "default",
  tagline = false,
  className = "",
}: BrandLogoProps) {
  const id = useId().replace(/:/g, "");
  const style = { "--mosa-logo-size": logoSizes[size] } as CSSProperties;

  return (
    <span className={`mosa-brand mosa-brand-${variant} mosa-brand-${size} ${className}`.trim()} style={style} aria-label="MOSA — Multi-tenant Online Store Assistant">
      <svg className="mosa-mark" viewBox="0 0 48 48" aria-hidden="true">
        {variant === "inverse" ? (
          <>
            <path d="M15.5 16.5v-3a8.5 8.5 0 0 1 17 0v3" fill="none" stroke="#fff" strokeWidth="2.8" strokeLinecap="round" />
            <path d="M8.5 17h31l-1.8 20.2a4 4 0 0 1-4 3.6H14.3a4 4 0 0 1-4-3.6L8.5 17Z" fill="none" stroke="#fff" strokeWidth="2.8" strokeLinejoin="round" />
            <path d="m14.5 34 4-12 5.5 8 5.5-8 4 12" fill="none" stroke="#fff" strokeWidth="3.1" strokeLinecap="round" strokeLinejoin="round" />
            <path d="M4 39c9 4 26 1 40-12" fill="none" stroke="#00d0ec" strokeWidth="2.8" strokeLinecap="round" />
            <path d="M33.5 28.5h7v5.4h-3l-2.2 1.6v-1.6h-1.8z" fill="#ff9b37" stroke="#fff" strokeWidth="1.1" strokeLinejoin="round" />
          </>
        ) : (
          <>
            <defs>
              <linearGradient id={`${id}-blue`} x1="7" y1="8" x2="41" y2="43" gradientUnits="userSpaceOnUse">
                <stop stopColor="#0877F9" />
                <stop offset="1" stopColor="#0648B9" />
              </linearGradient>
              <linearGradient id={`${id}-orange`} x1="10" y1="6" x2="39" y2="23" gradientUnits="userSpaceOnUse">
                <stop stopColor="#FF9A1F" />
                <stop offset="1" stopColor="#FF6500" />
              </linearGradient>
            </defs>
            <rect x="1.5" y="1.5" width="45" height="45" rx="14" fill={`url(#${id}-blue)`} />
            <path d="M15.5 17v-3.2a8.5 8.5 0 0 1 17 0V17" fill="none" stroke="#FF8A12" strokeWidth="3.6" strokeLinecap="round" />
            <path d="M9.5 17.5h29l2 20.2a4.5 4.5 0 0 1-4.5 4.9H12a4.5 4.5 0 0 1-4.5-4.9l2-20.2Z" fill="#fff" />
            <path d="M9.5 18h29l-1.2 5.7H10.7L9.5 18Z" fill={`url(#${id}-orange)`} />
            <path d="m14.8 34.7 3.2-11 5.7 8 5.7-8 3.2 11" fill="none" stroke="#0961D8" strokeWidth="3.1" strokeLinecap="round" strokeLinejoin="round" />
            <path d="M31.5 30.4c0-2.8 2.2-5 5-5h2.1c2.8 0 5 2.2 5 5v2.1c0 2.8-2.2 5-5 5h-1.7l-3.2 2v-3.1a5 5 0 0 1-2.2-4v-2Z" fill="#00B7D7" stroke="#fff" strokeWidth="1.5" strokeLinejoin="round" />
            <circle cx="35.9" cy="31.3" r=".9" fill="#fff" />
            <circle cx="39.1" cy="31.3" r=".9" fill="#fff" />
          </>
        )}
      </svg>
      <span className="mosa-brand-copy">
        <span className="mosa-wordmark">MOS<span>A</span></span>
        {tagline ? <span className="mosa-tagline">Multi-tenant Online Store Assistant</span> : null}
      </span>
    </span>
  );
}

const logoSizes: Record<NonNullable<BrandLogoProps["size"]>, string> = {
  xs: "28px",
  sm: "34px",
  md: "42px",
  lg: "50px",
};
