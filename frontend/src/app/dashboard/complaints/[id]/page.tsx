"use client";
import Link from "next/link";
import { useParams } from "next/navigation";
import { useEffect, useState } from "react";
import { get, post } from "@/lib/api";
import { dt, label } from "@/lib/format";
import { useLoad } from "@/lib/hooks";
import { useLanguage } from "@/lib/i18n";
import type { ComplaintDetail } from "@/lib/types";
import { Alert, ErrorText, Field, Loading, StatusBadge } from "@/components/ui";

export default function ComplaintPage() {
  const { t } = useLanguage();
  const { id } = useParams<{ id: string }>();
  const { data, error, loading, reload } = useLoad(() => get<ComplaintDetail>("staff", `/complaints/${id}`), [id]);
  const [note, setNote] = useState("");
  const [err, setErr] = useState<string | null>(null);
  const [ok, setOk] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);

  // Start from the answer already saved (if any), so staff can refine it before closing.
  useEffect(() => { if (data) setNote(data.complaint.staffNote ?? ""); }, [data]);

  async function move(status: "inProgress" | "resolved" | "rejected", done: string) {
    setBusy(true); setErr(null); setOk(null);
    try {
      await post("staff", `/complaints/${id}/update`, { status, ...(note.trim() ? { note: note.trim() } : {}) });
      setOk(done);
      await reload();
    } catch (e) { setErr(e instanceof Error ? e.message : "Could not update the complaint"); }
    finally { setBusy(false); }
  }

  const c = data?.complaint;
  const open = c !== undefined && (c.status === "new" || c.status === "inProgress");
  const canClose = note.trim().length >= 3;

  return (
    <div className="stack">
      <p style={{ margin: 0 }}><Link href="/dashboard/complaints">{t("← All complaints")}</Link></p>
      <ErrorText error={error ?? err} />
      <Loading loading={loading && !data} />
      {ok && <Alert kind="ok">{ok}</Alert>}
      {data && c && (
        <>
          <div className="row between">
            <h1 style={{ margin: 0 }}>{t("Complaint")} {c.number}</h1>
            <StatusBadge status={c.status} />
          </div>

          <div className="card stack">
            <div className="form-grid" style={{ alignItems: "start" }}>
              <div><div className="muted small">{t("Customer")}</div>{data.customer || "-"}{data.phone && <div className="muted small">{data.phone}</div>}</div>
              <div>
                <div className="muted small">{t("Order")}</div>
                {c.orderNumber ? (data.orderId ? <Link href={`/dashboard/orders/${data.orderId}`}>{c.orderNumber}</Link> : c.orderNumber) : t("Not linked to an order")}
              </div>
              <div><div className="muted small">{t("Problem")}</div>{t(label(c.kind))}</div>
              <div><div className="muted small">{t("Customer wants")}</div>{t(label(c.desired))}</div>
              <div><div className="muted small">{t("Sent")}</div>{dt(c.createdAt)}</div>
              <div><div className="muted small">{t("Last update")}</div>{dt(c.updatedAt)}</div>
            </div>
            <div>
              <div className="muted small">{t("What the customer said")}</div>
              <p style={{ whiteSpace: "pre-wrap", margin: "4px 0 0" }}>{c.description}</p>
            </div>
            {data.conversationId && (
              <div><Link href={`/dashboard/chat?open=${data.conversationId}`}>{t("Open the chat this ticket came from")}</Link></div>
            )}
          </div>

          {open ? (
            <div className="card stack">
              <h2 style={{ marginTop: 0 }}>{t("Handle this complaint")}</h2>
              <Field name="Your answer to the customer (they read it when they ask the assistant about this ticket). Up to 1000 characters.">
                <textarea rows={5} maxLength={1000} value={note} onChange={(e) => setNote(e.target.value)} placeholder={t("We are sorry about the torn stitching. We will send a new cap within 2 days.")} />
              </Field>
              <div className="row">
                {c.status === "new" && <button className="secondary" disabled={busy} onClick={() => void move("inProgress", "Marked as in progress.")}>{t("Start handling")}</button>}
                <button disabled={busy || !canClose} onClick={() => void move("resolved", "Complaint resolved.")}>{t("Resolve")}</button>
                <button className="secondary" disabled={busy || !canClose} onClick={() => void move("rejected", "Complaint rejected.")}>{t("Reject")}</button>
              </div>
              <p className="muted small" style={{ margin: 0 }}>{t("Resolve and Reject close the ticket and need an answer. Closed tickets cannot be reopened. Money and exchanges are handled on the order itself; the assistant never promises them.")}</p>
            </div>
          ) : (
            <div className="card stack">
              <h2 style={{ marginTop: 0 }}>{t("Closed")}</h2>
              {c.staffNote ? <p style={{ whiteSpace: "pre-wrap", margin: 0 }}>{c.staffNote}</p> : <p className="muted" style={{ margin: 0 }}>{t("No answer was saved.")}</p>}
            </div>
          )}
        </>
      )}
    </div>
  );
}
