"use client";
import { useEffect, useState } from "react";
import { splitChatCards } from "@/lib/chatCards";
import { useLanguage } from "@/lib/i18n";
import { get, post } from "@/lib/api";
import { dt, label } from "@/lib/format";
import { useLoad } from "@/lib/hooks";
import type { ChatThread, ConversationRow } from "@/lib/types";
import { Empty, ErrorText, Loading, StatusBadge } from "@/components/ui";

const FILTERS = ["needsHuman", "human", "ai", "closed"];

export default function ChatInbox() {
  const { t } = useLanguage();
  const [status, setStatus] = useState("needsHuman");
  const list = useLoad(() => get<ConversationRow[]>("staff", `/chat/conversations?status=${status}`), [status]);
  const [openId, setOpenId] = useState<string | null>(null);
  const [thread, setThread] = useState<ChatThread | null>(null);
  const [text, setText] = useState("");
  const [err, setErr] = useState<string | null>(null);

  async function loadThread(id: string) {
    try { setThread(await get<ChatThread>("staff", `/chat/conversations/${id}`)); setErr(null); }
    catch (e) { setErr(e instanceof Error ? e.message : "Could not load the conversation"); }
  }
  useEffect(() => { if (openId) void loadThread(openId); }, [openId]);
  // A link such as /dashboard/chat?open=<id> (from a complaint ticket) opens that conversation straight away.
  useEffect(() => {
    const id = new URLSearchParams(window.location.search).get("open");
    if (id && /^[0-9a-fA-F-]{36}$/.test(id)) setOpenId(id);
  }, []);
  // Keep the inbox and the open thread fresh.
  useEffect(() => {
    const t = window.setInterval(() => { void list.reload(); if (openId) void loadThread(openId); }, 8000);
    return () => window.clearInterval(t);
  // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [openId, status]);

  async function act(path: string, body?: unknown) {
    if (!openId) return;
    setErr(null);
    try { await post("staff", `/chat/conversations/${openId}/${path}`, body); setText(""); await loadThread(openId); await list.reload(); }
    catch (e) { setErr(e instanceof Error ? e.message : "Action failed"); }
  }

  return (
    <div className="stack">
      <h1>{t("Customer chat")}</h1>
      <div className="row">
        {FILTERS.map((f) => <button key={f} className={status === f ? "" : "secondary"} onClick={() => { setStatus(f); setOpenId(null); setThread(null); }}>{t(label(f))}</button>)}
      </div>
      <ErrorText error={list.error ?? err} />
      <div className="form-grid" style={{ gridTemplateColumns: "minmax(240px, 1fr) minmax(300px, 2fr)", alignItems: "start" }}>
        <div className="card" style={{ marginBottom: 0 }}>
          <Loading loading={list.loading && !list.data} />
          {list.data && list.data.length === 0 && <Empty>{t("No conversations here.")}</Empty>}
          {(list.data ?? []).map((c) => (
            <div key={c.id} onClick={() => setOpenId(c.id)} style={{ cursor: "pointer", padding: "8px 0", borderBottom: "1px solid var(--line)", fontWeight: openId === c.id ? 700 : 400 }}>
              <div className="row between"><span>{c.customerName ?? t("Guest")}</span><span className="muted small">{dt(c.lastMessageAt)}</span></div>
              <div className="muted small">{c.preview}</div>
              {c.handoffReason && <div className="small" style={{ color: "var(--warn)" }}>{t(c.handoffReason)}</div>}
            </div>
          ))}
        </div>
        <div className="card" style={{ marginBottom: 0 }}>
          {!thread ? <Empty>{t("Select a conversation.")}</Empty> : (
            <div className="stack">
              <div className="row between"><StatusBadge status={thread.status} />
                <span className="row">
                  {thread.status !== "ai" && thread.status !== "closed" && <button className="secondary small" onClick={() => void act("resume-ai")}>{t("Hand back to assistant")}</button>}
                  {thread.status !== "closed" && <button className="secondary small" onClick={() => void act("close")}>{t("Close")}</button>}
                </span></div>
              <div style={{ maxHeight: 360, overflowY: "auto", display: "flex", flexDirection: "column", gap: 8 }}>
                {thread.messages.map((m) => (
                  <div key={m.id} style={{ alignSelf: m.role === "customer" ? "flex-start" : "flex-end", maxWidth: "85%", padding: "6px 10px", borderRadius: 10, whiteSpace: "pre-wrap",
                    background: m.role === "customer" ? "var(--card)" : m.role === "staff" ? "var(--okbg)" : "var(--infobg)", border: "1px solid var(--line)" }}>
                    <div className="small muted">{t(label(m.role))} · {dt(m.createdAt)}</div>{splitChatCards(m.text).body}
                  </div>
                ))}
              </div>
              {thread.status !== "closed" && (
                <form className="row" onSubmit={(e) => { e.preventDefault(); if (text.trim()) void act("reply", { text: text.trim() }); }}>
                  <input className="grow" value={text} onChange={(e) => setText(e.target.value)} placeholder={t("Reply as a team member (the assistant stops until you hand back)")} maxLength={2000} />
                  <button disabled={!text.trim()}>{t("Send")}</button>
                </form>
              )}
            </div>
          )}
        </div>
      </div>
    </div>
  );
}
