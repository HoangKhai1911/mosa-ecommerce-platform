"use client";
import { useLanguage } from "@/lib/i18n";
import { changeSummary } from "@/lib/proposals";
import { useState } from "react";
import { del, get, patch, post } from "@/lib/api";
import { can, useLoad } from "@/lib/hooks";
import { useStaff } from "@/components/MeContext";
import { dt, prettyDetail } from "@/lib/format";
import type { AuditRow, Page, RoleRow, StaffMember } from "@/lib/types";
import { Alert, ErrorText, Field, Loading, StatusBadge } from "@/components/ui";

export default function StaffPage() {
  const { t } = useLanguage();
  const me = useStaff();
  const staff = useLoad(() => get<StaffMember[]>("staff", "/staff"), []);
  const roles = useLoad(() => (can(me, "role.manage") ? get<RoleRow[]>("staff", "/roles") : Promise.resolve([] as RoleRow[])), []);
  const catalog = useLoad(() => (can(me, "role.manage") ? get<string[]>("staff", "/roles/permissions") : Promise.resolve([] as string[])), []);
  const [msg, setMsg] = useState<string | null>(null);
  const [err, setErr] = useState<string | null>(null);
  const [inv, setInv] = useState({ email: "", roleId: "" });
  const [acc, setAcc] = useState({ email: "", roleId: "", temporaryPassword: "" });
  const [nr, setNr] = useState<{ name: string; perms: string[] }>({ name: "", perms: [] });
  const roleList = roles.data ?? [];
  const canPickRole = can(me, "role.manage");
  const [historyOf, setHistoryOf] = useState<StaffMember | null>(null);
  const [hp, setHp] = useState(1);
  const history = useLoad(
    () => (historyOf ? get<Page<AuditRow>>("staff", `/staff/${historyOf.membershipId}/activity?page=${hp}&pageSize=15`) : Promise.resolve(null as Page<AuditRow> | null)),
    [historyOf?.membershipId, hp],
  );
  const hd = history.data;
  const hPages = hd ? Math.max(1, Math.ceil(hd.total / hd.pageSize)) : 1;

  async function run(fn: () => Promise<unknown>, ok: string) {
    setErr(null); setMsg(null);
    try { await fn(); setMsg(ok); await Promise.all([staff.reload(), roles.reload()]); } catch (e) { setErr(e instanceof Error ? e.message : "Something went wrong"); }
  }

  return (
    <div className="stack">
      <h1>{t("Staff & roles")}</h1>
      <ErrorText error={staff.error ?? roles.error ?? err} />
      {msg && <Alert kind="ok">{msg}</Alert>}
      <Loading loading={staff.loading && !staff.data} />
      <div className="card tablewrap"><table>
        <thead><tr><th>{t("Email")}</th><th>{t("Role")}</th><th>{t("Status")}</th><th>{t("Last sign-in")}</th><th>{t("Last activity")}</th><th>{t("Actions (7 days)")}</th><th /></tr></thead>
        <tbody>{(staff.data ?? []).map((s) => (
          <tr key={s.membershipId}>
            <td>{s.email}</td>
            <td style={{ whiteSpace: "nowrap" }}>{s.role.isSystem || !canPickRole || roleList.length === 0 ? t(s.role.name) : (
              <select style={{ minWidth: 170 }} value={s.role.id} aria-label={`${t("Role")} ${s.email}`} onChange={(e) => {
                const next = roleList.find((r) => r.id === e.target.value);
                if (next && window.confirm(`${t("Change the role of")} ${s.email}: ${t(s.role.name)} → ${t(next.name)}?`)) void run(() => patch("staff", `/staff/${s.membershipId}`, { roleId: next.id }), "Role changed.");
              }}>
                {roleList.filter((r) => !r.isSystem).map((r) => <option key={r.id} value={r.id}>{t(r.name)}</option>)}
              </select>)}</td>
            <td><StatusBadge status={s.status.charAt(0).toLowerCase() + s.status.slice(1)} /></td>
            <td className="small" style={{ whiteSpace: "nowrap" }}>{s.lastSignInAt ? dt(s.lastSignInAt) : <span className="muted">{t("Never")}</span>}</td>
            <td className="small" style={{ whiteSpace: "nowrap" }}>{s.lastActiveAt ? dt(s.lastActiveAt) : <span className="muted">{t("No activity yet")}</span>}</td>
            <td>{s.actionsLast7Days}</td>
            <td><span className="row" style={{ flexWrap: "nowrap", whiteSpace: "nowrap" }}>
              <button className="secondary small" onClick={() => { setHistoryOf(s); setHp(1); }}>{t("History")}</button>
              {!s.role.isSystem && (
                <button className="secondary small" onClick={() => void run(() => patch("staff", `/staff/${s.membershipId}`, { status: s.status === "Active" ? "disabled" : "active" }), "Updated.")}>
                  {s.status === "Active" ? t("Disable") : t("Enable")}
                </button>)}
            </span></td>
          </tr>
        ))}</tbody>
      </table></div>

      {historyOf && (
        <div className="card stack" data-testid="staff-history">
          <div className="row between">
            <h2 style={{ margin: 0 }}>{t("Activity of")} {historyOf.email}</h2>
            <button className="secondary small" onClick={() => setHistoryOf(null)}>{t("Close")}</button>
          </div>
          <p className="muted small">{t("Everything this person did in the store, newest first. Entries cannot be edited or deleted.")}</p>
          <ErrorText error={history.error} />
          <Loading loading={history.loading && !hd} />
          {hd && hd.items.length === 0 && <p className="muted">{t("This person has not done anything yet.")}</p>}
          {hd && hd.items.length > 0 && (
            <div className="tablewrap"><table>
              <thead><tr><th>{t("When")}</th><th>{t("Action")}</th><th>{t("Details")}</th></tr></thead>
              <tbody>{hd.items.map((r) => (
                <tr key={r.id}><td>{dt(r.createdAt)}</td><td><strong>{t(r.action)}</strong></td><td><pre className="detail">{changeSummary(r.detail, t) ?? prettyDetail(r.detail)}</pre></td></tr>
              ))}</tbody>
            </table></div>
          )}
          {hd && (
            <div className="row between">
              <span className="muted small">{hd.total} {t("entries · page")}{" "}{hd.page} {t("of")}{" "}{hPages}</span>
              <span className="row">
                <button className="secondary small" disabled={hp <= 1} onClick={() => setHp(hp - 1)}>{t("Previous")}</button>
                <button className="secondary small" disabled={hp >= hPages} onClick={() => setHp(hp + 1)}>{t("Next")}</button>
              </span>
            </div>
          )}
        </div>
      )}

      <div className="card stack">
        <h2>{t("Create a staff account")}</h2>
        <p className="muted small">{t("Choose a role and a temporary password, and give both to the person. They sign in on the Staff tab of the Sign in page and must choose their own password first. The number of accounts is limited by your plan.")}</p>
        <div className="form-grid">
          <Field name={t("Email")}><input type="email" autoComplete="off" value={acc.email} onChange={(e) => setAcc({ ...acc, email: e.target.value })} /></Field>
          <Field name={t("Role")}>
            <select value={acc.roleId} onChange={(e) => setAcc({ ...acc, roleId: e.target.value })}>
              <option value="">{t("Choose…")}</option>{roleList.filter((r) => r.name !== "Owner").map((r) => <option key={r.id} value={r.id}>{t(r.name)}</option>)}
            </select>
          </Field>
          <Field name={t("Temporary password (at least 12 characters)")}><input type="text" autoComplete="off" minLength={12} maxLength={128} value={acc.temporaryPassword} onChange={(e) => setAcc({ ...acc, temporaryPassword: e.target.value })} /></Field>
        </div>
        <div><button disabled={!acc.email || !acc.roleId || acc.temporaryPassword.length < 12}
          onClick={() => void run(async () => { await post("staff", "/staff", acc); setAcc({ email: "", roleId: "", temporaryPassword: "" }); }, "Account created. Share the email and temporary password with the person.")}>{t("Create account")}</button></div>
        {!can(me, "role.manage") && <p className="muted small">{t("You need the role-management permission to pick a role.")}</p>}
      </div>

      <div className="card stack">
        <h2 style={{ marginTop: 0 }}>{t("Invite a team member")}</h2>
        <p className="muted small">{t("For people who already have an account, or when you prefer they set their own password by email.")}</p>
        <div className="form-grid">
          <Field name={t("Email")}><input type="email" value={inv.email} onChange={(e) => setInv({ ...inv, email: e.target.value })} /></Field>
          <Field name={t("Role")}>
            <select value={inv.roleId} onChange={(e) => setInv({ ...inv, roleId: e.target.value })}>
              <option value="">{t("Choose…")}</option>{roleList.filter((r) => r.name !== "Owner").map((r) => <option key={r.id} value={r.id}>{t(r.name)}</option>)}
            </select>
          </Field>
        </div>
        <div><button disabled={!inv.email || !inv.roleId} onClick={() => void run(async () => { await post("staff", "/staff/invitations", inv); setInv({ email: "", roleId: "" }); }, "Invitation sent by email.")}>{t("Send invitation")}</button></div>
        {!can(me, "role.manage") && <p className="muted small">{t("You need the role-management permission to pick a role.")}</p>}
      </div>

      {can(me, "role.manage") && (
        <>
          <h2>{t("Roles")}</h2>
          <div className="card tablewrap"><table>
            <thead><tr><th>{t("Role")}</th><th>{t("Members")}</th><th>{t("Permissions")}</th><th /></tr></thead>
            <tbody>{roleList.map((r) => (
              <tr key={r.id}><td><strong>{t(r.name)}</strong>{r.isSystem && <span className="badge"> {t("system")}</span>}</td><td>{r.members}</td>
                <td className="small muted">{r.permissions.map((x) => t(x)).join(", ")}</td>
                <td>{!r.isSystem && <button className="secondary small" onClick={() => { if (window.confirm(`${t("Delete role")} ${r.name}?`)) void run(() => del("staff", `/roles/${r.id}`), "Role deleted."); }}>{t("Delete")}</button>}</td></tr>
            ))}</tbody>
          </table></div>
          <div className="card stack">
            <h3 style={{ marginTop: 0 }}>{t("New role")}</h3>
            <Field name={t("Name")}><input value={nr.name} onChange={(e) => setNr({ ...nr, name: e.target.value })} style={{ maxWidth: 280 }} /></Field>
            <div className="grid" style={{ gridTemplateColumns: "repeat(auto-fill, minmax(190px, 1fr))", gap: 6 }}>
              {(catalog.data ?? []).map((p) => (
                <label key={p} className="check small"><input type="checkbox" checked={nr.perms.includes(p)} disabled={!can(me, p)}
                  onChange={(e) => setNr({ ...nr, perms: e.target.checked ? [...nr.perms, p] : nr.perms.filter((x) => x !== p) })} /> {t(p)}</label>
              ))}
            </div>
            <p className="muted small">{t("You can only grant permissions you hold yourself.")}</p>
            <div><button disabled={nr.name.trim().length < 2 || nr.perms.length === 0} onClick={() => void run(async () => { await post("staff", "/roles", { name: nr.name.trim(), permissions: nr.perms }); setNr({ name: "", perms: [] }); }, "Role created.")}>{t("Create role")}</button></div>
          </div>
        </>
      )}
    </div>
  );
}
