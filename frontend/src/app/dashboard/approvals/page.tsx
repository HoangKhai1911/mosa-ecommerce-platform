"use client";
import { useLanguage } from "@/lib/i18n";
import { useState } from "react";
import { get, post, qs } from "@/lib/api";
import { dt } from "@/lib/format";
import { can, useLoad } from "@/lib/hooks";
import { useStaff } from "@/components/MeContext";
import { detailRows, KIND_LABEL } from "@/lib/proposals";
import type { ChangeRow, Page } from "@/lib/types";
import { Alert, Empty, ErrorText, Loading, Pager, StatusBadge } from "@/components/ui";

export default function ApprovalsPage() {
  const { t } = useLanguage();
  const me = useStaff();
  const approver = can(me, "change.approve");
  const [status, setStatus] = useState("pending");
  const [page, setPage] = useState(1);
  const { data, error, loading, reload } = useLoad(() => get<Page<ChangeRow>>("staff", `/changes${qs({ status, page, pageSize: 20 })}`), [status, page]);
  const [msg, setMsg] = useState<string | null>(null);
  const [err, setErr] = useState<string | null>(null);

  async function act(id: string, action: "approve" | "reject" | "cancel", note: string, ok: string) {
    setErr(null); setMsg(null);
    try {
      await post("staff", `/changes/${id}/${action}`, action === "cancel" ? {} : { ...(note.trim() ? { note: note.trim() } : {}) });
      setMsg(ok);
      await reload();
    } catch (e) { setErr(e instanceof Error ? e.message : "Something went wrong"); await reload(); }
  }

  return (
    <div className="stack">
      <h1>{t("Proposals & approvals")}</h1>
      <p className="muted">{approver
        ? t("Review what your team proposes. A change takes effect only after you approve it.")
        : t("Changes you propose wait here until the store owner decides.")}</p>
      <div className="row">
        <select value={status} onChange={(e) => { setStatus(e.target.value); setPage(1); }} style={{ width: "auto" }} aria-label={t("Status")}>
          <option value="pending">{t("Waiting for a decision")}</option>
          <option value="approved">{t("Approved")}</option>
          <option value="rejected">{t("Rejected")}</option>
          <option value="cancelled">{t("Withdrawn")}</option>
          <option value="">{t("All statuses")}</option>
        </select>
      </div>
      <ErrorText error={error ?? err} />
      {msg && <Alert kind="ok">{msg}</Alert>}
      <Loading loading={loading && !data} />
      {data && data.items.length === 0 && <Empty>{status === "pending" ? "Nothing is waiting for a decision." : "No proposals found."}</Empty>}
      {data?.items.map((r) => <ProposalCard key={`${r.id}-${r.status}`} r={r} approver={approver} mine={r.requestedBy.toLowerCase() === me.email.toLowerCase()} onAct={act} />)}
      {data && <Pager page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />}
    </div>
  );
}

function ProposalCard({ r, approver, mine, onAct }: {
  r: ChangeRow; approver: boolean; mine: boolean;
  onAct: (id: string, action: "approve" | "reject" | "cancel", note: string, ok: string) => Promise<void>;
}) {
  const { t } = useLanguage();
  const [note, setNote] = useState("");
  const [busy, setBusy] = useState(false);
  const rows = detailRows(r);
  const run = async (action: "approve" | "reject" | "cancel", ok: string) => { setBusy(true); try { await onAct(r.id, action, note, ok); } finally { setBusy(false); } };

  return (
    <div className="card stack" data-testid="proposal">
      <div className="row between">
        <div><span className="muted small">{t(KIND_LABEL[r.kind] ?? r.kind)}</span><h2 style={{ margin: "2px 0 0" }}>{r.title}</h2></div>
        <StatusBadge status={r.status} />
      </div>
      <p className="muted small" style={{ margin: 0 }}>{t("Proposed by")} {r.requestedBy || t("a former team member")} · {dt(r.requestedAt)}</p>
      {r.reason && <p style={{ margin: 0, whiteSpace: "pre-wrap" }}><strong>{t("Reason")}:</strong> {r.reason}</p>}
      {rows.length > 0 && (
        <div className="tablewrap"><table>
          <thead><tr><th>{t("What")}</th><th>{t("Now")}</th><th>{t("Proposed")}</th></tr></thead>
          <tbody>{rows.map((x, i) => (
            <tr key={i}><td>{t(x.label)}</td><td className="muted">{x.before === undefined ? "—" : t(x.before)}</td><td><strong>{t(x.after)}</strong></td></tr>
          ))}</tbody>
        </table></div>
      )}
      {r.status === "pending" ? (
        <div className="stack">
          {approver && !mine && (
            <>
              <input value={note} maxLength={500} onChange={(e) => setNote(e.target.value)} placeholder={t("Note for the team (optional)")} aria-label={t("Note for the team (optional)")} />
              <div className="row">
                <button disabled={busy} onClick={() => void run("approve", "Approved and applied.")}>{t("Approve")}</button>
                <button className="secondary" disabled={busy} onClick={() => void run("reject", "Rejected.")}>{t("Reject")}</button>
              </div>
            </>
          )}
          {mine && <div><button className="secondary" disabled={busy} onClick={() => void run("cancel", "Proposal withdrawn.")}>{t("Withdraw")}</button></div>}
        </div>
      ) : (
        <p className="muted small" style={{ margin: 0 }}>
          {r.decidedBy ? `${t("Decided by")} ${r.decidedBy} · ${dt(r.decidedAt)}` : dt(r.decidedAt)}
          {r.decisionNote ? ` — ${r.decisionNote}` : ""}
        </p>
      )}
    </div>
  );
}
