// What every part of the demo seeder shares: the demo's API behind its access code, signing in as any of the lead's
// accounts (the demo's Sign in as), and SQL on the demo's database for what no endpoint makes (history, figures).
//
// Nothing secret is in this file. The access code and the database's root password are read on the server, from its
// .env, each time they are needed, and never printed or kept.
import { execFileSync } from "node:child_process";

export const SSH_HOST = process.env.DEMO_SSH ?? "handiz-demo";
export const SITE = process.env.DEMO_SITE ?? "https://system.handiz.org";
export const API = `${SITE}/api`;
const FOLDER = process.env.DEMO_FOLDER ?? "/opt/apps/handiz-system";

const sleep = (ms) => new Promise((r) => setTimeout(r, ms));

/** Runs a shell command on the demo server and returns what it printed. */
export function onServer(command, input) {
    return execFileSync("ssh", ["-o", "BatchMode=yes", SSH_HOST, command], {
        input, encoding: "utf8", maxBuffer: 64 * 1024 * 1024,
    });
}

let accessCookie = null;

/** The demo's access cookie: the code is read from the server's .env and sent once, never shown. */
async function access() {
    if (accessCookie) return accessCookie;
    const code = onServer(`grep -E '^DEMO_ACCESS_CODE=' ${FOLDER}/.env | cut -d= -f2- | tr -d '\\r"'`).trim();
    if (!code) throw new Error("No DEMO_ACCESS_CODE in the demo's .env.");
    const res = await fetch(`${API}/demo/access`, {
        method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify({ code }),
    });
    if (!res.ok) throw new Error(`The access code was refused: ${res.status}`);
    const cookie = res.headers.getSetCookie().find((c) => c.startsWith("idi_demo_access="));
    accessCookie = cookie.split(";")[0];
    return accessCookie;
}

/** A call to the demo's API, as `token`'s account when given. Retries when rate-limited. */
export async function api(method, path, { token, body, raw } = {}) {
    const cookie = await access();
    for (let attempt = 0; ; attempt++) {
        const res = await fetch(API + path, {
            method,
            headers: {
                Cookie: cookie,
                ...(body !== undefined && !(body instanceof FormData) ? { "Content-Type": "application/json" } : {}),
                ...(token ? { Authorization: `Bearer ${token}` } : {}),
            },
            body: body === undefined ? undefined : body instanceof FormData ? body : JSON.stringify(body),
        });
        if (res.status === 429 && attempt < 12) {
            await sleep(Number(res.headers.get("retry-after") ?? 10) * 1000 + 500);
            continue;
        }
        if (raw) return res;
        const text = await res.text();
        if (!res.ok) throw new Error(`${method} ${path} answered ${res.status}: ${text.slice(0, 500)}`);
        return text ? JSON.parse(text) : null;
    }
}

const tokens = new Map();

/** Signs in as one of the lead's accounts through the demo's Sign in as (no password), and keeps the token. */
export async function as(userId) {
    if (!tokens.has(userId)) {
        const signedIn = await api("POST", "/dev/sign-in", { body: { userId } });
        tokens.set(userId, signedIn.accessToken);
    }
    const token = tokens.get(userId);
    return {
        get: (path) => api("GET", path, { token }),
        post: (path, body) => api("POST", path, { token, body: body ?? {} }),
        put: (path, body) => api("PUT", path, { token, body: body ?? {} }),
        patch: (path, body) => api("PATCH", path, { token, body: body ?? {} }),
        del: (path) => api("DELETE", path, { token }),
        raw: (method, path, body) => api(method, path, { token, body, raw: true }),
        token,
    };
}

/** Runs SQL on the demo's database as root (the password is read on the server and never leaves it). */
export function sql(statements) {
    return onServer(
        `cd ${FOLDER} && P=$(grep -E '^MYSQL_ROOT_PASSWORD=' .env | cut -d= -f2- | tr -d '\\r"') && ` +
        `docker exec -i -e MYSQL_PWD="$P" id-indetails-db-1 mysql -uroot --default-character-set=utf8mb4 -N id_indetails_demo`,
        statements,
    );
}

/** A query's rows, each an object keyed by column. */
export function rows(query) {
    const out = onServer(
        `cd ${FOLDER} && P=$(grep -E '^MYSQL_ROOT_PASSWORD=' .env | cut -d= -f2- | tr -d '\\r"') && ` +
        `docker exec -i -e MYSQL_PWD="$P" id-indetails-db-1 mysql -uroot --default-character-set=utf8mb4 --batch id_indetails_demo`,
        query,
    ).trimEnd();
    if (!out) return [];
    const [head, ...lines] = out.split("\n");
    const keys = head.split("\t");
    return lines.map((line) => Object.fromEntries(line.split("\t").map((v, i) => [keys[i], v === "NULL" ? null : v])));
}

/** A string for SQL, quoted and escaped; null for null. */
export const q = (v) => (v === null || v === undefined ? "NULL" : typeof v === "number" ? String(v) : `'${String(v).replace(/\\/g, "\\\\").replace(/'/g, "''")}'`);

/* ---------------- dates: the company's time is Beirut (UTC+2 in winter) ---------------- */
export const TODAY = process.env.DEMO_TODAY ?? new Date().toISOString().slice(0, 10);
export function day(offset, from = TODAY) {
    const d = new Date(`${from}T00:00:00Z`);
    d.setUTCDate(d.getUTCDate() + offset);
    return d.toISOString().slice(0, 10);
}
/** A UTC timestamp for MySQL from a company-time day and hour. */
export const at = (dayKey, hour = 10, minute = 0) => {
    const d = new Date(`${dayKey}T00:00:00Z`);
    d.setUTCHours(hour - 2, minute);
    return d.toISOString().slice(0, 19).replace("T", " ");
};
export const isWeekday = (dayKey) => { const w = new Date(`${dayKey}T00:00:00Z`).getUTCDay(); return w >= 1 && w <= 5; };

/** Logs a step; a failed step is reported and the run goes on (each step is safe to run again). */
export async function step(name, fn) {
    process.stdout.write(`- ${name} … `);
    try {
        const result = await fn();
        console.log(result ?? "done");
    } catch (error) {
        console.log(`FAILED: ${error.message}`);
        process.exitCode = 1;
    }
}
