// Which messages he answers, with a fake Discord and a fake AI, costs nothing: node flow.mjs
import { register } from "node:module";
register("data:text/javascript," + encodeURIComponent(`export async function resolve(s,c,n){return s==="cloudflare:workers"?{url:"data:text/javascript,export class DurableObject{constructor(c,e){this.ctx=c;this.env=e}}",shortCircuit:true}:n(s,c)}`));
const { Shutter, askedBefore } = await import("./src/index.js"); const { looksLikeQuestion } = await import("./src/brain.js");
const BOT = "1569084025652650146", GUILD = "1569078623376515165", CLIPS = "1569084685982892092", GENERAL = "1569084684430868604", OWNER = "7";
let bad = 0; const ok = (n, c, x) => { if (!c) bad++; console.log(c ? "PASS" : "FAIL", n, c ? "" : JSON.stringify(x)); };
const user = { sam: "1", bob: "2", boss: OWNER, Shutter: BOT };
async function scene(list, answers = ["reply"]) { // list: [who, text, {re: index, at: seconds, ch}]
  const all = [], sent = [], asked = []; const t0 = Date.now(); let n = 0;
  const make = (who, text, o = {}) => { const ref = o.re != null ? all[o.re] : null, id = String(1000 + all.length);
    return { id, channel_id: o.ch || CLIPS, guild_id: GUILD, type: ref ? 19 : 0, content: text, author: { id: user[who], username: who, bot: who === "Shutter" }, member: { roles: [] }, attachments: [], timestamp: new Date(t0 + (o.at || 0) * 1000).toISOString(),
      mentions: [...(text.includes(BOT) ? [{ id: BOT }] : []), ...(ref ? [{ id: ref.author.id }] : [])], referenced_message: ref || undefined, message_reference: ref ? { message_id: ref.id } : undefined }; };
  globalThis.fetch = async (url, o = {}) => { url = String(url);
    if (url.includes("/typing")) return new Response("{}"); if (url.includes("/guilds/")) return Response.json({ owner_id: OWNER });
    if (url.includes("github.com")) return new Response("", { headers: { location: "x/v2.0.46" } });
    if (o.method === "POST") { const b = JSON.parse(o.body); if (b.message_reference) { sent.push({ to: b.message_reference.message_id, text: b.content }); const i = all.findIndex(m => m.id === b.message_reference.message_id); all.push(make("Shutter", b.content, { re: i, at: all[all.length - 1].at })); all[all.length - 1].timestamp = all[all.length - 2].timestamp; } return Response.json({}); }
    return Response.json([...all].reverse().slice(0, 14)); };
  const store = new Map(), ctx = { storage: { get: async k => structuredClone(store.get(k)), put: async (k, v) => void store.set(k, structuredClone(v)), delete: async k => store.delete(k), getAlarm: async () => null, setAlarm: async () => {}, deleteAlarm: async () => {} }, blockConcurrencyWhile: f => (ctx.ready = f()), waitUntil() {} };
  const AI = { run: async (m, p) => { if (/^You check answers/.test(p.messages[0].content)) return { response: '{"ok":true}', usage: {} }; asked.push(p.messages[p.messages.length - 1].content); const a = answers[Math.min(n++, answers.length - 1)]; return { response: JSON.stringify({ action: a, text: a === "skip" ? "" : "Sure thing!", quote: "" }), usage: {} }; } };
  const s = new Shutter(ctx, { AI, DISCORD_TOKEN: "x" }); await ctx.ready; s.heardAt = Date.now(); const log = console.log; console.log = () => {};
  for (const [who, text, o = {}] of list) { const m = make(who, text, o); all.push(m); if (who === "Shutter") continue; await s.onMessage(m); if (o.wait) continue; for (const q of s.queue) q.at = 0; await s.alarm(); }
  console.log = log; return { sent, asked, all };
}
const AT = `<@${BOT}>`;
let r = await scene([["sam", AT + " how do i zoom"]]); ok("a question with a ping", r.sent.length === 1 && r.sent[0].to === "1000", r.sent);
r = await scene([["sam", "where is the slow-mo setting"], ["boss", AT, { at: 20 }]]); ok("the owner only pings him: he answers the question above, to the one who asked", r.sent.length === 1 && r.sent[0].to === "1000", r.sent);
r = await scene([["sam", AT + " how do i zoom"], ["boss", AT, { at: 20 }]]); ok("ping right after his answer: no second answer", r.sent.length === 1, r.sent);
r = await scene([["sam", AT + " how do i zoom", { wait: 1 }], ["boss", AT, { at: 20 }]]); ok("ping while he is still on it: one answer", r.sent.length === 1 && r.sent[0].to === "1000", r.sent);
r = await scene([["bob", "look at this"], ["sam", "it won't turn off", { re: 0, at: 5 }], ["boss", AT, { re: 1, at: 20 }]]); ok("a ping as a reply answers that message", r.sent.length === 1 && r.sent[0].to === "1001", r.sent);
r = await scene([["bob", "nice clip"], ["sam", AT]]); ok("a ping with no question near it: hello", r.sent.length === 1 && r.sent[0].to === "1001", r.sent);
r = await scene([["sam", "how do i zoom?", { at: -7200 }], ["bob", AT]]); ok("an old question is left alone", r.sent[0].to === "1001", r.sent);
r = await scene([["sam", AT + " how do i zoom"], ["sam", "what does that mean bruh", { at: 40 }]]); ok("a follow-up without a ping", r.sent.length === 2 && r.sent[1].to === "1002" && /a moment ago/.test(r.asked[1]), r.sent);
r = await scene([["sam", "How to import custom presets", { ch: GENERAL }], ["sam", "What does that mean bruh", { ch: GENERAL, at: 40 }]]); ok("the same in general, where nobody pinged him at all", r.sent.length === 2, r.sent);
r = await scene([["sam", AT + " how do i zoom"], ["bob", "its in camera", { at: 20 }], ["sam", "oh ok where", { at: 40 }]]); ok("somebody else joined in: he stays out", r.sent.length === 1, r.sent);
r = await scene([["bob", "hi"], ["sam", AT + " how do i zoom"], ["sam", "lol what", { re: 0, at: 30 }]]); ok("a reply to somebody else is not for him", r.sent.length === 1, r.sent);
r = await scene([["bob", "hi all, how are you"], ["sam", "what a clip"]]); ok("chatting in clips: nothing", r.sent.length === 0 && r.asked.length === 0, r.sent);
r = await scene([["sam", AT + " whats an ideal blurstrength"]], ["skip", "reply"]); ok("he may not skip a real question", r.sent.length === 1 && r.asked.length === 2, r);
r = await scene([["sam", AT + " lol ok"]], ["skip", "reply"]); ok("but he may skip chatter", r.sent.length === 0 && r.asked.length === 1, r);
for (const q of ["whats an ideal blurstrength", "what's that", "hows it work", "where can i find it", "can i zoom"]) ok("question: " + q, looksLikeQuestion(q)); ok("no question", !looksLikeQuestion("nice clip") && !looksLikeQuestion("canned beans"));
console.log(bad ? bad + " FAILED" : "ALL PASS");
