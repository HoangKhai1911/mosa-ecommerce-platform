"use client";
import { useLanguage } from "@/lib/i18n";
import { useState } from "react";
import { del, download, get, upload } from "@/lib/api";
import { dt, label } from "@/lib/format";
import { can, useLoad } from "@/lib/hooks";
import { useStaff } from "@/components/MeContext";
import type { KybDoc, TenantMe } from "@/lib/types";
import { Alert, ErrorText, Field, Loading, StatusBadge } from "@/components/ui";

const TYPES = [
  { value: "BusinessLicense", text: "Business license" },
  { value: "IdCard", text: "ID card of the legal representative" },
  { value: "Other", text: "Other document" },
];
const kb = (n: number) => (n >= 1048576 ? `${(n / 1048576).toFixed(1)} MB` : `${Math.max(1, Math.round(n / 1024))} KB`);

export default function VerificationPage() {
  const { t } = useLanguage();
  const me = useStaff();
  const tenant = useLoad(() => get<TenantMe>("staff", "/tenant/me"), []);
  const docs = useLoad(() => get<KybDoc[]>("staff", "/tenant/kyb"), []);
  const [docType, setDocType] = useState("BusinessLicense");
  const [file, setFile] = useState<File | null>(null);
  const [busy, setBusy] = useState(false);
  const [err, setErr] = useState<string | null>(null);
  const [msg, setMsg] = useState<string | null>(null);
  const status = (tenant.data?.status ?? me.tenantStatus ?? "").toLowerCase();
  const editable = can(me, "company.write") && status !== "closed" && status !== "terminating";

  async function send() {
    if (!file) return;
    setErr(null); setMsg(null); setBusy(true);
    try {
      const f = new FormData();
      f.append("docType", docType);
      f.append("file", file);
      await upload("staff", "/tenant/kyb", f);
      setFile(null);
      (document.getElementById("kyb-file") as HTMLInputElement | null)?.value && ((document.getElementById("kyb-file") as HTMLInputElement).value = "");
      setMsg("Document uploaded.");
      await docs.reload();
    } catch (e) { setErr(e instanceof Error ? e.message : "Upload failed"); }
    finally { setBusy(false); }
  }

  async function remove(d: KybDoc) {
    if (!window.confirm(`${t("Remove")} ${d.fileName}?`)) return;
    setErr(null); setMsg(null);
    try { await del("staff", `/tenant/kyb/${d.id}`); await docs.reload(); }
    catch (e) { setErr(e instanceof Error ? e.message : "Could not remove the document"); }
  }

  const hasLicense = (docs.data ?? []).some((d) => d.docType === "BusinessLicense" && d.status !== "Rejected");
  return (
    <div className="stack">
      <h1>{t("Business verification")}</h1>
      <p className="muted small">{t("Upload your business license and ID so the platform can verify your company. Your store is already open; the platform may suspend it if the documents do not check out. PDF, PNG or JPEG, up to 5 MB each.")}</p>
      <ErrorText error={docs.error ?? tenant.error ?? err} />
      {msg && <Alert kind="ok">{msg}</Alert>}
      {editable && !hasLicense && <Alert kind="warn">{t("Upload your business license so the platform can verify your company.")}</Alert>}
      {!editable && <Alert kind="info">{t("Documents cannot be changed for this store.")}</Alert>}

      <div className="card stack">
        <h2>{t("Your documents")}</h2>
        <Loading loading={docs.loading && !docs.data} />
        {docs.data && docs.data.length === 0 && <p className="muted">{t("Nothing uploaded yet.")}</p>}
        {docs.data && docs.data.length > 0 && (
          <div className="tablewrap"><table>
            <thead><tr><th>{t("Type")}</th><th>{t("File")}</th><th>{t("Uploaded")}</th><th>{t("Status")}</th><th /></tr></thead>
            <tbody>{docs.data.map((d) => (
              <tr key={d.id}>
                <td>{t(label(d.docType.charAt(0).toLowerCase() + d.docType.slice(1)))}</td>
                <td>{d.fileName} <span className="muted small">{t("(")}{kb(d.sizeBytes)}{t(")")}</span></td>
                <td>{dt(d.createdAt)}</td>
                <td><StatusBadge status={d.status.charAt(0).toLowerCase() + d.status.slice(1)} />{d.reviewNote && <div className="muted small">{d.reviewNote}</div>}</td>
                <td><div className="row">
                  <button className="secondary small" onClick={() => void download("staff", `/tenant/kyb/${d.id}/file`, d.fileName).catch((e) => setErr(e instanceof Error ? e.message : "Download failed"))}>{t("Download")}</button>
                  {editable && d.status !== "Accepted" && <button className="secondary small" onClick={() => void remove(d)}>{t("Remove")}</button>}
                </div></td>
              </tr>
            ))}</tbody>
          </table></div>
        )}
      </div>

      {editable && (
        <form className="card form-grid" onSubmit={(e) => { e.preventDefault(); void send(); }}>
          <Field name={t("Document type")}>
            <select value={docType} onChange={(e) => setDocType(e.target.value)}>
              {TYPES.map((option) => <option key={option.value} value={option.value}>{t(option.text)}</option>)}
            </select>
          </Field>
          <Field name={t("File")}><input id="kyb-file" type="file" accept=".pdf,.png,.jpg,.jpeg,application/pdf,image/png,image/jpeg" onChange={(e) => setFile(e.target.files?.[0] ?? null)} /></Field>
          <div><button disabled={!file || busy}>{busy ? t("Uploading…") : t("Upload")}</button></div>
        </form>
      )}
    </div>
  );
}
