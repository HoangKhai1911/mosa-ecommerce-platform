/**
 * The assistant's reply may end with a line "[[products:slug-a,slug-b]]" that the server adds for the products it talked about.
 * The chat window turns it into product cards; every place that shows a chat message calls this first so the raw line is never printed.
 */
const CARDS_AT_END = /\n?\[\[products:([a-z0-9,-]*)\]\]\s*$/i;

export function splitChatCards(text: string): { body: string; slugs: string[] } {
  const m = CARDS_AT_END.exec(text);
  const body = (m ? text.slice(0, m.index) : text).replace(/⁣/g, "");
  const slugs = m ? m[1].split(",").map((s) => s.trim().toLowerCase()).filter(Boolean).slice(0, 6) : [];
  return { body, slugs };
}
