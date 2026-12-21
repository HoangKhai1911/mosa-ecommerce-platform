"use client";
import Link from "next/link";
import { useState } from "react";
import { get, qs } from "@/lib/api";
import { dt, label } from "@/lib/format";
import { useLoad } from "@/lib/hooks";
import { useLanguage } from "@/lib/i18n";
import type { ComplaintRow, Page } from "@/lib/types";
import { Empty, ErrorText, Loading, Pager, StatusBadge } from "@/components/ui";

const STATUSES = ["", "new", "inProgress", "resolved", "rejected"];

export default function ComplaintsPage() {
  const { t } = useLanguage();
  const [status, setStatus] = useState("");
  const [page, setPage] = useState(1);
  const { data, error, loading } = useLoad(
    () => get<Page<ComplaintRow>>("staff", `/complaints${qs({ status, page, pageSize: 20 })}`),
    [status, page],
  );
  return (
    <div className="stack">
      <h1>{t("Complaints")}</h1>
      <p className="muted">{t("Tickets that customers file through the AI assistant. Open ones (new and in progress) come first. Customers see your answer when they ask the assistant about their ticket.")}</p>
      <div className="row">
        {STATUSES.map((s) => (
          <button key={s || "all"} className={status === s ? "" : "secondary"} onClick={() => { setPage(1); setStatus(s); }}>
            {s ? t(label(s)) : t("All")}
          </button>
        ))}
      </div>
      <ErrorText error={error} />
      <Loading loading={loading && !data} />
      {data && data.items.length === 0 && <Empty>{status ? "No complaints with this status." : "No complaints yet."}</Empty>}
      {data && data.items.length > 0 && (
        <div className="card tablewrap">
          <table>
            <thead><tr><th>{t("Ticket")}</th><th>{t("Date")}</th><th>{t("Customer")}</th><th>{t("Order")}</th><th>{t("Problem")}</th><th>{t("Status")}</th></tr></thead>
            <tbody>
              {data.items.map((c) => (
                <tr key={c.id}>
                  <td><Link href={`/dashboard/complaints/${c.id}`}>{c.number}</Link></td>
                  <td>{dt(c.createdAt)}</td>
                  <td>{c.customer}{c.phone && <div className="muted small">{c.phone}</div>}</td>
                  <td>{c.orderNumber ?? "-"}</td>
                  <td>{t(label(c.kind))}</td>
                  <td><StatusBadge status={c.status} /></td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {data && <Pager page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />}
    </div>
  );
}
