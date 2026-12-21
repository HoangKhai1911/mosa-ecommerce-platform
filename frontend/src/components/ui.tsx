"use client";
import type { ReactNode } from "react";
import { label } from "@/lib/format";
import { useLanguage } from "@/lib/i18n";

export function Alert({ kind = "info", children }: { kind?: "info" | "bad" | "ok" | "warn"; children: ReactNode }) {
  const { t } = useLanguage();
  return <div className={`alert ${kind === "info" ? "" : kind}`} role={kind === "bad" ? "alert" : undefined}>{typeof children === "string" ? t(children) : children}</div>;
}

export function ErrorText({ error }: { error: string | null }) {
  const { t } = useLanguage();
  return error ? <Alert kind="bad">{t(error)}</Alert> : null;
}

export function Field({ name, children }: { name: string; children: ReactNode }) {
  const { t } = useLanguage();
  return (
    <label className="field">
      <span>{t(name)}</span>
      {children}
    </label>
  );
}

const TONE: Record<string, string> = {
  active: "ok", paid: "ok", succeeded: "ok", delivered: "ok", approved: "ok", accepted: "ok", resolved: "ok",
  pending: "warn", new: "warn", requested: "warn", processing: "warn", submitted: "warn", underReview: "warn", needsInfo: "warn", packed: "warn", shipped: "warn", draft: "warn",
  failed: "bad", cancelled: "bad", refunded: "bad", rejected: "bad", suspended: "bad", archived: "bad", terminating: "bad", closed: "bad",
};
export function StatusBadge({ status }: { status: string }) {
  const { t } = useLanguage();
  return <span className={`badge ${TONE[status] ?? ""}`}>{t(label(status))}</span>;
}

export function Loading({ loading }: { loading: boolean }) {
  const { t } = useLanguage();
  return loading ? <p className="muted">{t("Loading…")}</p> : null;
}

export function Empty({ children }: { children: ReactNode }) {
  const { t } = useLanguage();
  return <p className="muted">{typeof children === "string" ? t(children) : children}</p>;
}

export function Pager({ page, pageSize, total, onPage }: { page: number; pageSize: number; total: number; onPage: (p: number) => void }) {
  const { t } = useLanguage();
  const pages = Math.max(1, Math.ceil(total / pageSize));
  if (pages <= 1) return null;
  // Changing page also brings the top of the list back into view (the buttons sit below a long list).
  const go = (p: number) => { onPage(p); if (typeof window !== "undefined") window.scrollTo({ top: 0, behavior: "smooth" }); };
  return (
    <div className="row" style={{ marginTop: 12 }}>
      <button className="secondary small" disabled={page <= 1} onClick={() => go(page - 1)}>{t("Previous")}</button>
      <span className="muted small">{t(`Page ${page} of ${pages}`)}</span>
      <button className="secondary small" disabled={page >= pages} onClick={() => go(page + 1)}>{t("Next")}</button>
    </div>
  );
}
