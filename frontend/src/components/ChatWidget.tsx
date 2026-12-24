"use client";
import Link from "next/link";
import { Fragment, useCallback, useEffect, useRef, useState } from "react";
import { ApiError, api, getTokens, pub, type Scope } from "@/lib/api";
import { splitChatCards } from "@/lib/chatCards";
import { chatIdentity, GUEST } from "@/lib/chatIdentity";
import { dt, vnd } from "@/lib/format";
import type { ChatCards, ChatLatest, ChatMsg, ChatPublicStatus, ChatReply, ChatStaffHistory, ChatThread } from "@/lib/types";
import { useLanguage } from "@/lib/i18n";
import { ProductArt } from "@/components/ProductArt";
import { RatingLine } from "@/components/Reviews";

type Saved = { id: string; secret: string | null };
type Tab = "ai" | "staff";
const savedKey = (slug: string) => `ecom.chat.${slug}`;
const staffKey = (slug: string) => `ecom.chat.${slug}.staff`;
/** The "a team reply was not looked at yet" marker belongs to one person: a guest keeps the plain key, a signed-in shopper has their own. */
const seenKey = (slug: string, who: string) => (who === GUEST ? `ecom.chat.${slug}.staff-seen` : `ecom.chat.${slug}.staff-seen.${who}`);
/**
 * The assistant conversation this browser has open, tagged with whoever started it ("guest" or the shopper's id). A conversation is only ever
 * offered to the person who started it: one left behind by somebody else, or by an older version that did not tag it, is forgotten here
 * (the server refuses it anyway).
 */
const load = (slug: string, who: string): Saved | null => {
  try {
    const raw = window.localStorage.getItem(savedKey(slug));
    if (!raw) return null;
    const v = JSON.parse(raw) as Partial<Saved> & { owner?: string };
    if (v.owner === who && typeof v.id === "string") return { id: v.id, secret: v.secret ?? null };
    window.localStorage.removeItem(savedKey(slug));
  } catch { /* unreadable: treated as nothing saved */ }
  return null;
};
const remember = (slug: string, who: string, v: Saved) => {
  try { window.localStorage.setItem(savedKey(slug), JSON.stringify({ id: v.id, secret: v.secret, owner: who })); } catch { /* optional */ }
};
const forget = (slug: string) => {
  try { window.localStorage.removeItem(savedKey(slug)); } catch { /* optional */ }
};
/** A guest cannot be recognised by the server, so the conversations they had with the team are remembered in this browser (the newest few). */
const loadGuestStaff = (slug: string): Saved[] => {
  try { const r = window.localStorage.getItem(staffKey(slug)); const v = r ? JSON.parse(r) : []; return Array.isArray(v) ? (v as Saved[]) : []; } catch { return []; }
};
const storeGuestStaff = (slug: string, list: Saved[]) => {
  try { window.localStorage.setItem(staffKey(slug), JSON.stringify(list.slice(-5))); } catch { /* optional */ }
};
/** Once somebody signs in, what the guest wrote to the team in this browser is dropped: it stays apart from the account. */
const forgetGuestStaff = (slug: string) => {
  try { window.localStorage.removeItem(staffKey(slug)); } catch { /* optional */ }
};
const readSeen = (slug: string, who: string): string | null => { try { return window.localStorage.getItem(seenKey(slug, who)); } catch { return null; } };
const writeSeen = (slug: string, who: string, v: string) => { try { window.localStorage.setItem(seenKey(slug, who), v); } catch { /* optional */ } };
const isOpenWithTeam = (status: string) => status === "needsHuman" || status === "human";
/** The assistant's own name usually says it is an AI ("MOSA AI"); the extra badge is only for names that do not. */
const nameSaysAi = (name: string) => /\bAI\b/i.test(name);

/** One-tap questions in an empty chat. The English text is the key: it is translated by t() and then sent as the customer's message. */
function quickReplies(signedIn: boolean): string[] {
  return [
    "Suggest a few products",
    "Any products on sale?",
    "What are the delivery fee and time?",
    ...(signedIn ? ["Show my recent orders", "How many points do I have?"] : []),
  ];
}

/**
 * Product cards under an assistant reply: who sells (brand and registered business name), then for each product its picture, name,
 * price, stars and a link to the product page. The server decides which products; this only draws them.
 */
function ProductCards({ slug, slugs, onLoaded }: { slug: string; slugs: string[]; onLoaded?: () => void }) {
  const { t } = useLanguage();
  const key = slugs.join(",");
  const [cards, setCards] = useState<ChatCards | null>(null);
  useEffect(() => {
    let live = true;
    pub<ChatCards>(`/store/${slug}/products/cards?slugs=${encodeURIComponent(key)}`).then((c) => { if (live) { setCards(c); window.setTimeout(() => onLoaded?.(), 0); } }).catch(() => undefined);
    return () => { live = false; };
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [slug, key]);
  if (!cards || cards.items.length === 0) return null;
  const s = cards.store;
  return (
    <div className="chat-cards">
      <div className="chat-cards-seller">
        {t("Sold by")} <b>{s.brand || s.name}</b>
        {s.legalName ? ` · ${s.legalName}` : ""}
        {s.ordersSold > 0 ? ` · ${s.ordersSold} ${t("orders delivered")}` : ""}
      </div>
      {cards.items.map((p) => (
        <Link key={p.id} className="chat-card" href={`/s/${slug}/p/${p.slug}`}>
          <ProductArt store={slug} name={p.name} imageId={p.imageId} />
          <span className="chat-card-body">
            <span className="chat-card-name">{p.name}</span>
            <span className="chat-card-price">{vnd(p.minPriceVnd)}</span>
            <RatingLine rating={p.rating} count={p.reviewCount} />
            <span className="chat-card-link">{t("View product details")} →</span>
          </span>
        </Link>
      ))}
    </div>
  );
}

/**
 * Floating customer-care chat with two tabs: the AI assistant (a fresh conversation each time) and the store's staff (every conversation with the
 * team is kept and shown again). The assistant is on in every store; the button is only hidden while the store's status is unknown (store not found)
 * or when the store asks shoppers to sign in first and this shopper has not.
 */
export function ChatWidget({ slug }: { slug: string }) {
  const { t } = useLanguage();
  const scope: Scope = `shop:${slug}`;
  const [status, setStatus] = useState<ChatPublicStatus | null>(null);
  const [open, setOpen] = useState(false);
  const [tab, setTabState] = useState<Tab>("ai");
  // The tab the shopper used last in this browser tab: reopening the window lands where they were, unless a staff reply is waiting.
  const tabKey = `ecom.chat.${slug}.tab`;
  const setTab = useCallback((next: Tab) => {
    setTabState(next);
    try { sessionStorage.setItem(tabKey, next); } catch { /* private mode: the memory is a nicety */ }
  }, [tabKey]);
  const lastTab = (): Tab => {
    try { return sessionStorage.getItem(tabKey) === "staff" ? "staff" : "ai"; } catch { return "ai"; }
  };
  // Assistant tab: one conversation.
  const [saved, setSaved] = useState<Saved | null>(null);
  const [msgs, setMsgs] = useState<ChatMsg[]>([]);
  const [convStatus, setConvStatus] = useState("ai");
  const [handedOver, setHandedOver] = useState(false);
  // Staff tab: every conversation in which the team took part (or was asked to).
  const [staffConvs, setStaffConvs] = useState<ChatThread[]>([]);
  const [seen, setSeen] = useState<string | null>(null);
  const [text, setText] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const bottom = useRef<HTMLDivElement>(null);
  // The assistant's latest open conversation is looked up once per page load (and never right after "New chat", which means a fresh start).
  const restoreTried = useRef(false);
  // Who is using the window: the signed-in shopper (their id) or "guest" (null until the first look at the browser). The window shows the chat of one
  // person at a time; see the effect below.
  const [who, setWho] = useState<string | null>(null);
  const viewRef = useRef<string | null>(null);

  const signedIn = Boolean(getTokens(scope));
  const headers = useCallback((s: Saved | null) => (s?.secret ? { "X-Chat-Secret": s.secret } : undefined), []);

  useEffect(() => {
    pub<ChatPublicStatus>(`/store/${slug}/chat/status`).then(setStatus).catch(() => setStatus(null));
  }, [slug]);

  // Follow who is signed in, here and in other browser tabs: signing in, signing out, another account, an expired session.
  useEffect(() => {
    const check = () => setWho(chatIdentity(scope));
    check();
    window.addEventListener("ecom-session", check);
    window.addEventListener("storage", check);
    return () => { window.removeEventListener("ecom-session", check); window.removeEventListener("storage", check); };
  }, [scope]);

  // The window belongs to one person at a time. When that person changes (sign-in, sign-out, another account), or the store does, everything the
  // previous one had in it is dropped: the conversation, the Staff tab, the unread dot. What a guest typed never moves into an account, and an account's
  // chat is never shown to a guest; a signed-in shopper gets their own latest conversation back from the server.
  useEffect(() => {
    if (who === null) return;
    const view = `${slug}|${who}`;
    const before = viewRef.current;
    viewRef.current = view;
    if (before !== null && before !== view) {
      restoreTried.current = false;
      setMsgs([]); setConvStatus("ai"); setHandedOver(false); setStaffConvs([]); setText(""); setError(null); setBusy(false);
      setTab("ai");
    }
    setSaved(load(slug, who));                     // a conversation saved by somebody else is removed from this browser, not offered
    if (who !== GUEST) forgetGuestStaff(slug);     // what a guest wrote to the team stays out of the account
    setSeen(readSeen(slug, who));
  }, [who, slug, setTab]);

  /** Reads the Staff tab from the server: a signed-in customer's history, or the conversations this browser started as a guest. */
  const loadStaff = useCallback(async () => {
    const me = chatIdentity(scope);
    try {
      if (me !== GUEST) {
        const h = await api<ChatStaffHistory>(scope, `/store/${slug}/chat/staff`);
        if (chatIdentity(scope) === me) setStaffConvs(h.conversations);   // not when somebody else is using the window by now
        return;
      }
      const mine = loadGuestStaff(slug);
      const got = await Promise.all(mine.map((g) => api<ChatThread>(scope, `/store/${slug}/chat/${g.id}`, { headers: headers(g) }).then((th) => ({ g, th })).catch(() => ({ g, th: null }))));
      if (chatIdentity(scope) !== me) return;
      const kept = got.filter((x) => x.th !== null);
      if (kept.length !== mine.length) storeGuestStaff(slug, kept.map((x) => x.g));
      setStaffConvs(kept.map((x) => x.th as ChatThread).sort((a, b) => (a.messages[0]?.createdAt ?? "").localeCompare(b.messages[0]?.createdAt ?? "")));
    } catch { /* keep what is shown; the next poll tries again */ }
  }, [scope, slug, headers]);

  /** The conversation now belongs to the team: it moves to the Staff tab and the assistant tab starts clean. */
  const handOver = useCallback((conversationId: string, secret: string | null) => {
    restoreTried.current = true;
    forget(slug); setSaved(null); setMsgs([]); setConvStatus("ai");
    if (chatIdentity(scope) === GUEST) storeGuestStaff(slug, [...loadGuestStaff(slug).filter((g) => g.id !== conversationId), { id: conversationId, secret }]);
    setHandedOver(true);
    setTab("staff");
    void loadStaff();
  }, [scope, slug, loadStaff, setTab]);

  const refresh = useCallback(async (s: Saved) => {
    const me = chatIdentity(scope);
    try {
      const th = await api<ChatThread>(scope, `/store/${slug}/chat/${s.id}`, { headers: headers(s) });
      if (chatIdentity(scope) !== me) return;   // somebody else is using the window by now: this answer is not theirs
      // The team took it over (or it was handed on) since the customer was last here: it belongs in the Staff tab.
      if (isOpenWithTeam(th.status)) { handOver(s.id, s.secret); return; }
      setMsgs(th.messages);
      setConvStatus(th.status);
    } catch {
      if (chatIdentity(scope) !== me) return;
      forget(slug); // the conversation no longer exists for us: start fresh next time
      setSaved(null); setMsgs([]);
    }
  }, [scope, slug, headers, handOver]);

  useEffect(() => { if (open && saved) void refresh(saved); }, [open, saved, refresh]);
  // Nothing saved in this browser but the customer is signed in: pick up their latest open conversation with the assistant (kept on the server).
  useEffect(() => {
    if (!open || saved || restoreTried.current || who === null || who === GUEST) return;
    restoreTried.current = true;
    api<ChatLatest>(scope, `/store/${slug}/chat/latest`).then((r) => {
      if (!r.thread || chatIdentity(scope) !== who) return;
      const next: Saved = { id: r.thread.conversationId, secret: null };
      remember(slug, who, next); setSaved(next); setMsgs(r.thread.messages); setConvStatus(r.thread.status);
    }).catch(() => undefined);
  }, [open, saved, scope, slug, who]);

  // Know early whether the team wrote back (also while the window is closed), and refresh the Staff tab whenever the window opens.
  const enabled = status !== null;
  useEffect(() => { if (enabled && (signedIn || loadGuestStaff(slug).length > 0)) void loadStaff(); }, [enabled, signedIn, who, slug, loadStaff]);
  useEffect(() => { if (open && enabled) void loadStaff(); }, [open, enabled, loadStaff]);
  // While the team is expected to answer, look for replies: every 6 seconds in the open window, every 20 seconds behind the button.
  const teamOpen = staffConvs.length > 0 && isOpenWithTeam(staffConvs[staffConvs.length - 1].status);
  useEffect(() => {
    if (!teamOpen) return;
    const timer = window.setInterval(() => { if (document.visibilityState !== "hidden") void loadStaff(); }, open ? 6000 : 20000);
    return () => window.clearInterval(timer);
  }, [teamOpen, open, loadStaff]);

  // A team reply the customer has not looked at yet shows as a dot on the button and on the Staff tab.
  let lastStaffAt: string | null = null;
  for (const c of staffConvs) for (const m of c.messages) if (m.role === "staff" && (lastStaffAt === null || m.createdAt > lastStaffAt)) lastStaffAt = m.createdAt;
  const viewingStaff = open && tab === "staff";
  const unread = lastStaffAt !== null && (seen === null || lastStaffAt > seen) && !viewingStaff;
  useEffect(() => { if (viewingStaff && lastStaffAt && lastStaffAt !== seen && who !== null) { setSeen(lastStaffAt); writeSeen(slug, who, lastStaffAt); } }, [viewingStaff, lastStaffAt, seen, slug, who]);

  // Follow the newest message; an empty tab (welcome box, hand-over note) is read from its top.
  const scrollBox = useRef<HTMLDivElement>(null);
  const shown = tab === "ai" ? msgs : staffConvs;
  useEffect(() => {
    if (!open) return;
    if (shown.length === 0) { if (scrollBox.current) scrollBox.current.scrollTop = 0; }
    else bottom.current?.scrollIntoView({ block: "end" });
  }, [shown, open, tab]);
  // The Escape key closes the window (the × button in its header does the same).
  useEffect(() => {
    if (!open) return;
    const onKey = (e: KeyboardEvent) => { if (e.key === "Escape") setOpen(false); };
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, [open]);

  async function send(preset?: string) {
    const message = (preset ?? text).trim();
    if (!message || busy) return;
    const me = chatIdentity(scope);   // who is writing: an answer that arrives after somebody else took over the window is ignored
    setBusy(true); setError(null); if (preset === undefined) setText("");
    const tmp: ChatMsg = { id: `tmp-${Date.now()}`, role: "customer", text: message, createdAt: new Date().toISOString() };
    if (tab === "ai") {
      setHandedOver(false);
      setMsgs((m) => [...m, tmp]);
      const post = (s: Saved | null) => api<ChatReply>(scope, `/store/${slug}/chat`, {
        method: "POST", body: { ...(s ? { conversationId: s.id } : {}), message }, headers: headers(s),
      });
      try {
        let current = saved;
        let r: ChatReply;
        try {
          r = await post(current);
        } catch (e) {
          // The saved conversation is not available to this person (it was somebody else's, or it is gone): carry on in a new one with the same message.
          if (!current || !(e instanceof ApiError) || e.status !== 404) throw e;
          if (chatIdentity(scope) !== me) return;
          current = null;
          forget(slug); setSaved(null); setMsgs([tmp]); setConvStatus("ai");
          r = await post(null);
        }
        if (chatIdentity(scope) !== me) return;
        // A guest's conversation opens with its secret; an account's opens by the account, so no secret is kept for it.
        const secret = me === GUEST ? (r.secret ?? current?.secret ?? null) : null;
        if (r.status !== "ai") handOver(r.conversationId, secret);   // the assistant asked the team in (or the daily limit was reached)
        else {
          const next: Saved = { id: r.conversationId, secret };
          remember(slug, me, next); setSaved(next); setConvStatus(r.status);
          if (r.reply) setMsgs((m) => [...m, { id: `a-${Date.now()}`, role: "assistant", text: r.reply!, createdAt: new Date().toISOString() }]);
        }
        // The assistant can empty the cart or place an order: let the header's cart badge catch up.
        window.dispatchEvent(new Event("ecom-cart"));
      } catch (e) {
        if (chatIdentity(scope) === me) setError(e instanceof Error ? e.message : "Could not send the message");
      } finally {
        setBusy(false);
      }
      return;
    }
    // Staff tab: the message goes to the team, in the conversation they are in, or a new one when there is none open.
    const last = staffConvs[staffConvs.length - 1];
    const target = last && last.status !== "closed" ? last : null;
    setStaffConvs((list) => target
      ? list.map((c) => (c.conversationId === target.conversationId ? { ...c, messages: [...c.messages, tmp] } : c))
      : [...list, { conversationId: `tmp-${tmp.id}`, status: "needsHuman", messages: [tmp] }]);
    try {
      const guest = target ? loadGuestStaff(slug).find((g) => g.id === target.conversationId) ?? null : null;
      const r = await api<ChatReply>(scope, `/store/${slug}/chat`, {
        method: "POST", body: { ...(target ? { conversationId: target.conversationId } : {}), message, toStaff: true }, headers: headers(guest),
      });
      if (me === GUEST && chatIdentity(scope) === GUEST) storeGuestStaff(slug, [...loadGuestStaff(slug).filter((g) => g.id !== r.conversationId), { id: r.conversationId, secret: r.secret ?? guest?.secret ?? null }]);
    } catch (e) {
      if (chatIdentity(scope) === me) setError(e instanceof Error ? e.message : "Could not send the message");
    } finally {
      await loadStaff();   // replaces the temporary message with what the server stored
      setBusy(false);
    }
  }

  function newAiChat() {
    restoreTried.current = true; forget(slug); setSaved(null); setMsgs([]); setConvStatus("ai"); setHandedOver(false); setError(null);
  }

  if (!status) return null;
  if (!status.allowAnonymous && !getTokens(scope)) return null;

  const aiName = status.assistantName;
  const lastConv = staffConvs[staffConvs.length - 1];
  const message = (m: ChatMsg) => {
    const { body, slugs } = splitChatCards(m.text);
    return (
      <div key={m.id} style={{
        alignSelf: m.role === "customer" ? "flex-end" : "flex-start", maxWidth: "92%", padding: "6px 10px", borderRadius: 10, whiteSpace: "pre-wrap",
        background: m.role === "customer" ? "var(--brand)" : "var(--infobg)", color: m.role === "customer" ? "var(--brand-ink)" : "var(--text)",
      }}>
        {m.role === "staff" && <div className="small" style={{ opacity: 0.7 }}>{t("Staff")}</div>}
        {m.role === "assistant" && tab === "staff" && <div className="small" style={{ opacity: 0.7 }}>{aiName}</div>}
        {body}
        {slugs.length > 0 && <ProductCards slug={slug} slugs={slugs} onLoaded={() => bottom.current?.scrollIntoView({ block: "end" })} />}
      </div>
    );
  };

  return (
    <div className="chat">
      {!open ? (
        <button className="chat-launch" onClick={() => { setTab(unread || (teamOpen && lastTab() === "staff") ? "staff" : "ai"); setOpen(true); }} style={{ float: "right" }} title={aiName}>
          {t("Chat & support")}
          {unread && <span className="chat-dot" role="status" aria-label={t("New reply from staff")} />}
        </button>
      ) : (
        <div className="card" style={{ marginBottom: 0, boxShadow: "0 8px 24px rgba(0,0,0,.18)" }}>
          <div className="row between">
            <span className="chat-title"><strong>{status.storeName || slug}</strong></span>
            <span className="row">
              {tab === "ai" && <button className="secondary small" onClick={newAiChat}>{t("New chat")}</button>}
              <button type="button" className="secondary chat-close" onClick={() => setOpen(false)} aria-label={t("Close chat")} title={t("Close chat")}>×</button>
            </span>
          </div>
          <div className="chat-tabs" role="tablist">
            <button type="button" role="tab" aria-selected={tab === "ai"} className={`chat-tab${tab === "ai" ? " active" : ""}`} onClick={() => { setTab("ai"); setError(null); }}>
              <span className="chat-tab-name">{aiName}</span>
              {!nameSaysAi(aiName) && <span className="chat-ai-badge" title={t("This assistant is an AI")}>AI</span>}
            </button>
            <button type="button" role="tab" aria-selected={tab === "staff"} className={`chat-tab${tab === "staff" ? " active" : ""}`} onClick={() => { setTab("staff"); setError(null); }}>
              <span className="chat-tab-name">{t("Staff")}</span>
              {unread && <span className="chat-dot" role="status" aria-label={t("New reply from staff")} />}
            </button>
          </div>
          <div className="chat-scroll" ref={scrollBox}>
            {tab === "ai" ? (
              <>
                {handedOver && <div className="chat-note">{t("Your chat was passed to the staff. Continue it in the Staff tab; here you can ask the assistant something new.")}</div>}
                {msgs.length === 0 && (
                  <div className="chat-welcome">
                    <p>{t("Hi, I'm {name}, the AI assistant of {store}. I can suggest products, check delivery fees and times, look up your orders and points, or bring in a team member.").replace("{name}", () => aiName).replace("{store}", () => status.storeName || slug)}</p>
                    {convStatus === "ai" && (
                      <div className="chat-chips">
                        {quickReplies(signedIn).map((q) => (
                          <button key={q} type="button" className="chat-chip" disabled={busy} onClick={() => void send(t(q))}>{t(q)}</button>
                        ))}
                        <button type="button" className="chat-chip" disabled={busy} onClick={() => setTab("staff")}>{t("I'd like to talk to a team member")}</button>
                      </div>
                    )}
                    <p className="muted small">{t("AI replies can be wrong. Check the price and stock on the product page before you order.")}</p>
                  </div>
                )}
                {msgs.map(message)}
              </>
            ) : (
              <>
                {staffConvs.length === 0 && (
                  <div className="chat-welcome">
                    <p>{t("Write to the staff of {store} directly. Their replies and everything you wrote stay here, so you can come back to them at any time.").replace("{store}", () => status.storeName || slug)}</p>
                    <p className="muted small">{t("For a quick question about products or delivery, the assistant answers straight away in the other tab.")}</p>
                  </div>
                )}
                {staffConvs.map((c) => (
                  <Fragment key={c.conversationId}>
                    <div className="chat-day">{dt(c.messages[0]?.createdAt)}{c.status === "closed" ? ` · ${t("closed")}` : ""}</div>
                    {c.messages.map(message)}
                  </Fragment>
                ))}
                {lastConv && isOpenWithTeam(lastConv.status) && <p className="muted small" style={{ margin: 0 }}>{t("A team member will reply here. Keep this window open or come back later.")}</p>}
                {lastConv?.status === "ai" && <p className="muted small" style={{ margin: 0 }}>{t("The staff handed this chat back to the assistant. Write here to ask them again.")}</p>}
                {lastConv?.status === "closed" && <p className="muted small" style={{ margin: 0 }}>{t("The staff closed this chat. Write a new message to open another one.")}</p>}
                {!signedIn && staffConvs.length > 0 && <p className="muted small" style={{ margin: 0 }}>{t("Sign in to keep your chats with the staff on every device. This guest chat stays separate from your account.")}</p>}
              </>
            )}
            {busy && tab === "ai" && <div className="muted small">{t("Typing…")}</div>}
            <div ref={bottom} />
          </div>
          {tab === "ai" && convStatus === "closed" && <p className="muted small">{t("This chat is closed. Start a new one.")}</p>}
          {error && <div className="alert bad">{t(error)}</div>}
          <form className="row" onSubmit={(e) => { e.preventDefault(); void send(); }}>
            <input className="grow" value={text} maxLength={1000} onChange={(e) => setText(e.target.value)}
              placeholder={tab === "ai" ? t("Type your question") : t("Write to the staff")} disabled={tab === "ai" && convStatus === "closed"} />
            <button disabled={busy || !text.trim() || (tab === "ai" && convStatus === "closed")}>{t("Send")}</button>
          </form>
        </div>
      )}
    </div>
  );
}
