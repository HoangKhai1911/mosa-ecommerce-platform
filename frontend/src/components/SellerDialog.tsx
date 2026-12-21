"use client";
import { useLanguage } from "@/lib/i18n";
import { useEffect, useRef, useState } from "react";
import { pubPost } from "@/lib/api";
import { ErrorText, Field } from "@/components/ui";

/** "Sell on MOSA": a business leaves its email and receives the registration link. */
export function SellerDialog({ open, onClose }: { open: boolean; onClose: () => void }) {
  const { t } = useLanguage();
  const ref = useRef<HTMLDialogElement>(null);
  const [email, setEmail] = useState("");
  const [sent, setSent] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  useEffect(() => {
    const d = ref.current;
    if (!d) return;
    if (open && !d.open) d.showModal();
    if (!open && d.open) d.close();
  }, [open]);

  async function submit() {
    setBusy(true);
    setError(null);
    try {
      await pubPost("/business/start", { email });
      setSent(email);
    } catch (e) {
      setError(e instanceof Error ? e.message : "Could not send the link");
    } finally {
      setBusy(false);
    }
  }

  return (
    <dialog ref={ref} className="dialog" onClose={() => { setSent(null); setError(null); onClose(); }} onClick={(e) => { if (e.target === ref.current) onClose(); }}>
      <div className="stack">
        <div className="row between">
          <h2 style={{ margin: 0 }}>{t("Sell on MOSA")}</h2>
          <button type="button" className="secondary small" aria-label={t("Close")} onClick={onClose}>{t("✕")}</button>
        </div>
        {sent ? (
          <>
            <p>{t("We sent a registration link to")}{" "}<strong>{sent}</strong>{t(". Open it to confirm your email and set up your store. The link works once and expires in 48 hours.")}</p>
            <button onClick={onClose}>{t("Done")}</button>
          </>
        ) : (
          <form className="stack" onSubmit={(e) => { e.preventDefault(); void submit(); }}>
            <p className="muted small">{t("Enter your business email. We will send you a link to register your business and open your store. No approval needed.")}</p>
            <ErrorText error={error} />
            <Field name={t("Business email")}>
              <input type="email" required autoFocus value={email} onChange={(e) => setEmail(e.target.value.trim())} placeholder={t("owner@yourcompany.vn")} />
            </Field>
            <button className="accent" disabled={busy || !email}>{busy ? t("Sending…") : t("Send link")}</button>
          </form>
        )}
      </div>
    </dialog>
  );
}
