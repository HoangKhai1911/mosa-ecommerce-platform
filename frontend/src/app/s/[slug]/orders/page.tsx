"use client";
import { useLanguage } from "@/lib/i18n";
import Link from "next/link";
import { useParams } from "next/navigation";
import { useState } from "react";
import { get, qs, type Scope } from "@/lib/api";
import { dt, label, vnd } from "@/lib/format";
import { useLoad } from "@/lib/hooks";
import type { OrderRow, Page } from "@/lib/types";
import { Empty, ErrorText, Loading, Pager, StatusBadge } from "@/components/ui";

export default function MyOrders() {
  const { t } = useLanguage();
  const { slug } = useParams<{ slug: string }>();
  const scope: Scope = `shop:${slug}`;
  const [page, setPage] = useState(1);
  const { data, error, loading } = useLoad(() => get<Page<OrderRow>>(scope, `/my/orders${qs({ page, pageSize: 10 })}`), [scope, page]);
  return (
    <div className="stack">
      <h1>{t("My orders")}</h1>
      <ErrorText error={error} />
      <Loading loading={loading && !data} />
      {data && data.items.length === 0 && <Empty>{t("You have no orders yet.")}</Empty>}
      <div className="card tablewrap" style={{ display: data && data.items.length ? "block" : "none" }}>
        <table>
          <thead><tr><th>{t("Order")}</th><th>{t("Date")}</th><th>{t("Payment")}</th><th>{t("Status")}</th><th className="right">{t("Total")}</th></tr></thead>
          <tbody>
            {(data?.items ?? []).map((o) => (
              <tr key={o.id}>
                <td><Link href={`/s/${slug}/orders/${o.id}`}>{o.number}</Link></td>
                <td>{dt(o.createdAt)}</td><td>{t(label(o.paymentMethod))}</td><td><StatusBadge status={o.status} /></td><td className="right">{vnd(o.totalVnd)}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>
      {data && <Pager page={data.page} pageSize={data.pageSize} total={data.total} onPage={setPage} />}
    </div>
  );
}
