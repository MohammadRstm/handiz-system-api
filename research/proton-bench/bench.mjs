// node bench.mjs <label> <port> <plan.json> <runs> <at once>: asks a local benchmark API every question of the plan and
// keeps each answer in runs/<label>/. A run already kept isn't asked again. See README.md.
import { readFileSync, writeFileSync, mkdirSync, existsSync } from "node:fs";
const [label, port, planFile, reps, width] = process.argv.slice(2);
const API = `http://127.0.0.1:${port}/api`, dir = `runs/${label}`;
mkdirSync(dir, { recursive: true });
const post = (p, body, h = {}) => fetch(API + p, { method: "POST", headers: { "Content-Type": "application/json", ...h }, body: JSON.stringify(body) });
const acc = await post("/demo/access", { code: process.env.BENCH_ACCESS_CODE ?? "" });
if (!acc.ok) throw new Error("access " + acc.status + (await acc.text()).slice(0, 300));
const Cookie = acc.headers.getSetCookie().find((c) => c.startsWith("idi_demo_access=")).split(";")[0];
const tokens = {};
async function auth(id) {
  if (!tokens[id]) { const r = await post("/dev/sign-in", { userId: id }, { Cookie }); if (!r.ok) throw new Error("sign-in " + r.status); tokens[id] = (await r.json()).accessToken; }
  return { Cookie, Authorization: `Bearer ${tokens[id]}` };
}
async function ask(as, conversationId, text) {
  const t0 = Date.now(), s = () => (Date.now() - t0) / 1000;
  const res = await post("/proton/messages/stream", { conversationId, text }, await auth(as));
  if (!res.ok) return { question: text, http: res.status, body: (await res.text()).slice(0, 500), seconds: s() };
  const out = { question: text, tools: [], drafts: {} };
  let buf = "", ev = ""; const dec = new TextDecoder();
  for await (const chunk of res.body) {
    buf += dec.decode(chunk, { stream: true });
    for (let i; (i = buf.indexOf("\n")) >= 0; ) {
      const line = buf.slice(0, i).trimEnd(); buf = buf.slice(i + 1);
      if (line.startsWith("event:")) ev = line.slice(6).trim();
      else if (line.startsWith("data:")) {
        const d = JSON.parse(line.slice(5));
        if (ev === "status") { if (d.tool) out.tools.push(d.tool); }
        else if (ev === "delta") { out.first_words ??= s(); out.drafts[d.trip] = (out.drafts[d.trip] ?? "") + d.text; }
        else if (ev === "done") out.response = d; else if (ev === "error") out.error = d;
      }
    }
  }
  out.seconds = s(); return out;
}
const jobs = [];
for (let r = 1; r <= Number(reps); r++) for (const c of JSON.parse(readFileSync(planFile, "utf8"))) jobs.push({ ...c, file: `${dir}/${c.id}-${r}.json`, run: `${c.id}-${r}` });
async function worker() {
  for (let j; (j = jobs.shift()); ) {
    if (existsSync(j.file)) continue;
    const trace = { id: j.id, run: j.run, as: j.as ?? 1, turns: [] }; let conv = null;
    for (const text of j.turns) { const t = await ask(trace.as, conv, text); conv = t.response?.conversationId ?? conv; trace.turns.push(t); }
    writeFileSync(j.file, JSON.stringify(trace, null, 1));
    const t = trace.turns.at(-1);
    console.log(`${label} ${j.run} ${t.seconds.toFixed(1)}s limited=${t.response?.limited} chars=${t.response?.reply?.length ?? JSON.stringify(t.error ?? t.body)}`);
  }
}
await Promise.all(Array.from({ length: Number(width) }, worker));
