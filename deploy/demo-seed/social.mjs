// Social media beyond the posts the lead came with: the analytics' gaps and history, boosts (made through the API, which
// the demo's stand-in for Meta answers for free, then dated back), what people did after seeing a post (visits to the
// website and enquiries), saved Higgsfield prompts, what Higgsfield made in past months (inserted, so nothing is paid)
// and a Plan with Proton run.
import { randomUUID } from "node:crypto";
import { as, at, day, q, rows, sql, step, TODAY } from "./lib.mjs";

const KARIM = 1, NOUR = 25, JAD = 26;
const IG = 2;

/** A steady pseudo-random number for a key, so a re-run writes the same figures. */
function jitter(key, spread) {
    let h = 0;
    for (const c of key) h = (h * 31 + c.charCodeAt(0)) | 0;
    return 1 + ((Math.abs(h) % 1000) / 1000 - 0.5) * 2 * spread;
}

export async function seedSocial() {
    const karim = await as(KARIM);
    const nour = await as(NOUR);

    await step("Social: today's figures and what the platforms give", async () => {
        try { await karim.post("/social/analytics/refresh"); } catch { /* read in the last 5 minutes */ }
        try { await karim.post("/social/analytics/metric-checks/run"); } catch { /* checked in the last 5 minutes */ }
        return "read";
    });

    await step("Social: days missing from the accounts' daily figures", async () => {
        let filled = 0;
        for (const { account_id: account } of rows("SELECT DISTINCT account_id FROM social_account_metrics")) {
            const days = rows(`SELECT day, followers, reach, views FROM social_account_metrics WHERE account_id=${account} ORDER BY day`);
            for (let i = 1; i < days.length; i++) {
                const a = days[i - 1], b = days[i];
                const gap = Math.round((new Date(b.day) - new Date(a.day)) / 86_400_000);
                for (let k = 1; k < gap; k++) {
                    const d = day(k, a.day), f = k / gap;
                    const mix = (x, y) => Math.round((Number(x) + (Number(y) - Number(x)) * f) * jitter(`${account}${d}${x}`, 0.12));
                    sql(`INSERT INTO social_account_metrics (account_id, day, followers, reach, views, fetched_at)
                         VALUES (${account}, ${q(d)}, ${Math.round(Number(a.followers) + (b.followers - a.followers) * f)}, ${mix(a.reach, b.reach)}, ${mix(a.views, b.views)}, ${q(at(d, 23))});`);
                    filled++;
                }
            }
        }
        return `${filled} days`;
    });

    await step("Social: 60 days of Instagram's content and follower splits", async () => {
        const today = rows(`SELECT metric, dimension, \`key\`, value FROM social_account_breakdowns WHERE account_id=${IG} AND day=${q(TODAY)}`);
        if (!today.length) return "nothing to copy from today";
        const have = new Set(rows(`SELECT DISTINCT day FROM social_account_breakdowns WHERE account_id=${IG}`).map((r) => r.day));
        const values = [];
        for (let i = 1; i <= 60; i++) {
            const d = day(-i);
            if (have.has(d)) continue;
            for (const r of today) values.push(`(${IG}, ${q(d)}, ${q(r.metric)}, ${q(r.dimension)}, ${q(r.key)}, ${Math.max(1, Math.round(Number(r.value) * jitter(d + r.key + r.metric, 0.3) * (1 - i / 200)))})`);
        }
        for (let i = 0; i < values.length; i += 300) {
            sql(`INSERT INTO social_account_breakdowns (account_id, day, metric, dimension, \`key\`, value) VALUES ${values.slice(i, i + 300).join(",")};`);
        }
        return `${values.length} rows`;
    });

    await step("Social: boosts (ads), dated back", async () => {
        if (rows("SELECT id FROM social_ad_campaigns LIMIT 1").length) return "already";
        await karim.put("/social/ads/caps", { perBoost: 800, perMonth: 4000 });
        // published feed and reel posts, oldest first, with their platform
        const targets = rows(`SELECT t.id, a.platform, t.placement, DATE(t.published_at) d FROM social_post_targets t JOIN social_accounts a ON a.id=t.account_id
                               WHERE t.status='published' AND t.placement IN ('feed','reel') ORDER BY t.published_at`);
        const fb = targets.filter((t) => t.platform === "facebook");
        const ig = targets.filter((t) => t.platform === "instagram");
        const audience = (places) => ({
            places, ageMin: 25, ageMax: 60, facebook: true, instagram: true,
            interests: [{ id: "6003107902433", name: "Architecture" }, { id: "6003384248805", name: "Interior design" }],
        });
        const lebanon = [{ key: "LB", name: "Lebanon", kind: "country" }];
        const gulf = [{ key: "SA", name: "Saudi Arabia", kind: "country" }, { key: "AE", name: "United Arab Emirates", kind: "country" }];
        // [target, goal, daily budget, days, places, start (days ago), name, extra]
        const plans = [
            [ig[Math.floor(ig.length * 0.2)], "seen", 15, 14, lebanon, 70, "Al Shafa Resort: long stays", {}],
            [fb[Math.floor(fb.length * 0.3)], "leads", 20, 21, gulf, 58, "Consultations in the Gulf", { leadFormId: "900000000000001" }],
            [ig[Math.floor(ig.length * 0.45)], "seen", 12, 10, lebanon, 44, "ISF School: campus in the pines", {}],
            [fb[Math.floor(fb.length * 0.6)], "messages", 10, 14, lebanon, 30, "Ask us about your villa", { chat: "messenger" }],
            [ig[Math.floor(ig.length * 0.8)], "seen", 18, 21, gulf, 12, "AQA Riyadh: the piazza", {}],
            [fb[Math.floor(fb.length * 0.85)], "leads", 22, 30, gulf, 9, "Project enquiries, Riyadh and Dubai", { leadFormId: "900000000000002" }],
        ];
        let made = 0;
        for (const [target, goal, dailyBudget, days, places, startedAgo, name, extra] of plans) {
            if (!target) continue;
            const boost = await karim.post("/social/ads/boosts", { targetId: Number(target.id), goal, dailyBudget, days, audience: audience(places), housing: false, name, ...extra });
            const id = boost.id ?? rows(`SELECT id FROM social_ad_campaigns ORDER BY id DESC LIMIT 1`)[0].id;
            const starts = day(-startedAgo), ends = day(days - startedAgo);
            sql(`UPDATE social_ad_campaigns SET starts_at=${q(at(starts, 8))}, ends_at=${q(at(ends, 23))}, created_at=${q(at(day(-1, starts), 17))}, updated_at=${q(at(starts, 8))} WHERE id=${id};`);
            made++;
        }
        // their figures: the demo reads the last week itself; the days before are written here
        try { await karim.post("/social/ads/refresh"); } catch { /* read in the last 5 minutes */ }
        for (const c of rows("SELECT id, goal, daily_budget, DATE(starts_at) s, DATE(ends_at) e FROM social_ad_campaigns")) {
            const last = c.e < TODAY ? c.e : TODAY;
            const have = new Set(rows(`SELECT day FROM social_ad_metrics WHERE campaign_id=${c.id}`).map((r) => r.day));
            const values = [];
            for (let d = c.s; d <= last; d = day(1, d)) {
                if (have.has(d)) continue;
                const spend = Math.round(Number(c.daily_budget) * jitter(c.id + d, 0.15) * 100) / 100;
                const reach = Math.round(spend * 210 * jitter(d + c.id, 0.25)), impressions = Math.round(reach * 1.6);
                const clicks = Math.round(impressions * 0.013 * jitter(c.id + d + "c", 0.3));
                const messages = c.goal === "messages" ? Math.round(clicks * 0.12) : null;
                const leads = c.goal === "leads" ? Math.round(clicks * 0.06) : null;
                values.push(`(${c.id}, ${q(d)}, ${spend}, ${reach}, ${impressions}, ${clicks}, ${q(messages)}, ${q(leads)}, ${q(at(d, 23, 30))})`);
            }
            if (values.length) sql(`INSERT INTO social_ad_metrics (campaign_id, day, spend, reach, impressions, clicks, messages, leads, fetched_at) VALUES ${values.join(",")};`);
        }
        // one paused while running, to show it
        const running = rows(`SELECT id FROM social_ad_campaigns WHERE goal='seen' AND ends_at > NOW() ORDER BY id LIMIT 1`)[0];
        if (running) { try { await karim.post(`/social/ads/${running.id}/pause`); } catch { /* already */ } }
        return `${made} boosts`;
    });

    await step("Social: what happened to the boosts' leads", async () => {
        // the demo's stand-in for Meta brings the leads in every 15 minutes once the lead boosts exist
        const leads = rows("SELECT id FROM social_leads WHERE status='new' ORDER BY sent_at");
        if (!leads.length) return "no leads yet: run again in 15 minutes";
        if (rows("SELECT id FROM social_leads WHERE status<>'new' LIMIT 1").length) return "already";
        const plan = [["contacted", "Called; sending the company profile."], ["became_client", "Signed for the villa concept.", 3], ["not_interested", "Looking for a contractor only."],
            ["contacted", "Meeting booked for next week."], ["contacted", "Asked for fees by email."], ["not_interested", "Budget far below a design fee."]];
        let handled = 0;
        for (const [i, [status, note, clientId]] of plan.entries()) {
            const lead = leads[Math.floor((i * leads.length) / plan.length)];
            if (!lead) continue;
            await karim.patch(`/social/leads/${lead.id}`, { status, note, ...(clientId ? { clientId } : {}) });
            handled++;
        }
        return `${handled} handled`;
    });

    await step("Social: visits to the website from posts and boosts", async () => {
        if (rows("SELECT id FROM social_link_visits LIMIT 1").length) return "already";
        const campaigns = rows("SELECT id FROM social_campaigns WHERE deleted_at IS NULL ORDER BY id").map((r) => r.id);
        const values = [];
        for (let i = 1; i <= 60; i++) {
            const d = day(-i);
            const tags = [["instagram", "social", "hl-bio", 22], ["instagram", "social", `hl-c${campaigns[i % campaigns.length]}`, 9],
                ["facebook", "social", `hl-c${campaigns[(i + 3) % campaigns.length]}`, 6], ["instagram", "paid_social", `hl-c${campaigns[(i + 5) % campaigns.length]}`, 14]];
            for (const [source, medium, campaign, base] of tags) {
                const sessions = Math.max(1, Math.round(base * jitter(d + campaign + medium, 0.5)));
                const contacts = i % 9 === 0 && medium === "paid_social" ? 1 : 0;
                values.push(`(${q(d)}, ${q(source)}, ${q(medium)}, ${q(campaign)}, ${sessions}, ${Math.max(1, Math.round(sessions * 0.82))}, ${contacts}, ${q(at(day(1, d), 6))})`);
            }
        }
        sql(`INSERT IGNORE INTO social_link_visits (day, source, medium, campaign, sessions, visitors, contact_sends, read_at) VALUES ${values.join(",")};`);
        return `${values.length} rows`;
    });

    await step("Social: enquiries from the website", async () => {
        if (rows("SELECT id FROM website_enquiries LIMIT 1").length) return "already";
        const c = rows("SELECT id FROM social_campaigns WHERE deleted_at IS NULL ORDER BY id").map((r) => r.id);
        // [name, email, phone, message, source, medium, campaign, days ago, status, note, client]
        const list = [
            ["Nadine Haddad", "nadine.haddad@example.com", "+961 3 412 778", "We bought a plot in Batroun and would like a modern villa with a pool. Could we meet in January?", "instagram", "paid_social", `hl-c${c[0]}`, 52, "became_client", "Signed for concept design.", 4],
            ["Omar Khatib", "omar.khatib@example.com", "+971 50 118 2290", "Looking for an architect for a boutique hotel in Ras Al Khaimah, about 40 keys.", "instagram", "social", `hl-c${c[1]}`, 41, "contacted", "Call booked with Karim.", null],
            ["Lea Sfeir", "lea.sfeir@example.com", null, "Do you do interior design only? Our apartment in Achrafieh needs a full renovation.", "instagram", "social", "hl-bio", 33, "contacted", "Sent our interiors portfolio.", null],
            ["Fahad Al Saud", "fahad.alsaud@example.com", "+966 55 902 4471", "We are planning a wellness clinic in Riyadh and liked the MUV project.", "facebook", "paid_social", `hl-c${c[3]}`, 27, "became_client", "Turned into the Riyadh clinic proposal.", 5],
            ["Maria Gonzalez", "maria.g@example.com", null, "Student at AUB: are you taking interns next summer?", "instagram", "social", "hl-bio", 21, "not_interested", "Pointed to the careers page.", null],
            ["Ziad Karam", "ziad.karam@example.com", "+961 70 551 203", "We need a site supervisor for a 6-storey residential building in Jounieh.", "facebook", "social", `hl-c${c[4]}`, 15, "contacted", null, null],
            ["Hessa Al Mansoori", "hessa.m@example.com", "+971 56 330 9182", "Interested in a villa cluster similar to Cascades, Dubai. What is your fee structure?", "instagram", "paid_social", `hl-c${c[5]}`, 9, "new", null, null],
            ["Paul Abi Nader", "paul.abinader@example.com", null, "Saw the ANATOMA pavilions: do you design small chalets in the mountains?", "instagram", "social", `hl-c${c[7]}`, 5, "new", null, null],
            ["Rania Youssef", "rania.youssef@example.com", "+961 3 220 914", "Our restaurant in Mar Mikhael needs a new interior before the summer season.", "instagram", "social", "hl-bio", 2, "new", null, null],
            ["Karl Stephan", "karl.stephan@example.com", null, "Can you send your company profile? We are shortlisting architects for a school in Zahle.", null, null, null, 1, "new", null, null],
        ];
        sql(list.map(([name, email, phone, message, source, medium, campaign, ago, status, note, client]) => {
            const received = at(day(-ago), 11 + (ago % 6));
            const handled = status === "new" ? null : at(day(-ago + 1), 10);
            return `INSERT INTO website_enquiries (name, email, phone, message, source, medium, campaign, received_at, status, note, handled_by_id, handled_at, client_id)
                    VALUES (${q(name)}, ${q(email)}, ${q(phone)}, ${q(message)}, ${q(source)}, ${q(medium)}, ${q(campaign)}, ${q(received)}, ${q(status)}, ${q(note)}, ${handled ? NOUR : "NULL"}, ${q(handled)}, ${q(client)});`;
        }).join("\n"));
        return `${list.length} enquiries`;
    });

    await step("Social: saved Higgsfield prompts", async () => {
        if (rows("SELECT id FROM social_prompts LIMIT 1").length) return "already";
        const prompts = [
            ["relight", "Golden hour, villa", "Warm low sun from the west, long soft shadows across the terrace, the pool catching the light. Keep every material as it is."],
            ["relight", "Blue hour, interiors lit", "Just after sunset: deep blue sky, every interior light on and warm, a soft glow on the facade."],
            ["animate", "Slow push to the entrance", "A slow, steady camera move towards the main entrance at eye level, trees moving gently in a light breeze."],
            ["animate", "Drone rise over the site", "The camera rises slowly from ground level to a high view of the whole site, ending on the roofs."],
            ["stage", "Warm minimal living room", "Low oak furniture, linen sofa in sand, a jute rug, one large plant, nothing on the walls but one framed drawing."],
            ["stage", "Mediterranean terrace", "Teak table for eight, white cushions, terracotta pots with olive trees, string lights overhead."],
            ["transition", "Empty to furnished", "The empty room fills with furniture piece by piece, the light stays the same."],
            ["transition", "Day to night, facade", "The same view from midday to night, lights coming on floor by floor."],
        ];
        for (const [kind, name, text] of prompts) await nour.post("/social/prompts", { kind, name, text });
        return `${prompts.length} prompts`;
    });

    await step("Social: what Higgsfield made (past months, nothing paid now)", async () => {
        if (rows("SELECT id FROM social_generations LIMIT 1").length) return "already";
        try { await karim.post("/social/generations/budget/caps", { amountUsd: 20, note: "Demo month cap" }); } catch { /* set already */ }
        sql(`INSERT INTO social_generation_caps (month, amount_usd, note, set_by_id, set_at) VALUES
             ('2026-10-01', 15, 'First month trying Higgsfield', ${KARIM}, ${q(at("2026-10-01", 9))}),
             ('2026-11-01', 20, 'More for the Gulf campaign', ${KARIM}, ${q(at("2026-11-01", 9))});`);
        const photos = rows(`SELECT id, name, kind, width, height FROM social_assets WHERE kind='photo' AND status='ready' AND deleted_at IS NULL AND source<>'generated' ORDER BY id`);
        const videos = rows(`SELECT id FROM social_assets WHERE kind='video' AND status='ready' AND deleted_at IS NULL AND source<>'generated' ORDER BY id`);
        // a plan run Proton did, that some of them belong to
        sql(`INSERT INTO social_plan_runs (started_by_id, date_from, date_to, status, cost_usd, created_at, started_at, finished_at, media_limit_usd)
             VALUES (${KARIM}, ${q(day(-12))}, ${q(day(2))}, 'done', 0.86, ${q(at(day(-13), 16))}, ${q(at(day(-13), 16, 1))}, ${q(at(day(-13), 16, 9))}, 3);`);
        const run = rows("SELECT id FROM social_plan_runs ORDER BY id DESC LIMIT 1")[0].id;
        const camps = rows("SELECT id, name FROM social_campaigns WHERE deleted_at IS NULL ORDER BY id LIMIT 3");
        camps.forEach((camp, i) => sql(`INSERT INTO social_plan_run_campaigns (run_id, campaign_id, position, status, posts_scheduled, cost_usd, summary, started_at, finished_at)
             VALUES (${run}, ${camp.id}, ${i}, 'done', ${3 - (i % 2)}, ${[0.31, 0.27, 0.28][i]}, ${q(`Planned ${3 - (i % 2)} posts for ${camp.name.split(":")[0]} over two weeks, alternating feed and reel.`)}, ${q(at(day(-13), 16, 1 + i * 2))}, ${q(at(day(-13), 16, 3 + i * 2))});`));
        // [kind, preset, source photo index, status, cost, days ago, by, by Proton, error]
        const jobs = [
            ["relight", "golden_hour", 9, "done", 0.18, 60, NOUR, 0, null],
            ["relight", "dusk", 30, "done", 0.18, 55, NOUR, 0, null],
            ["stage", "warm_minimal", 44, "done", 0.22, 47, JAD, 0, null],
            ["animate", "push_in", 2, "done", 0.84, 40, NOUR, 0, null],
            ["relight", "night", 61, "failed", 0, 33, JAD, 0, "Higgsfield couldn't finish this one: nothing was charged."],
            ["stage", "mediterranean", 75, "done", 0.22, 26, NOUR, 0, null],
            ["animate", "orbit", 90, "done", 1.12, 19, KARIM, 0, null],
            ["relight", "golden_hour", 101, "done", 0.18, 13, NOUR, 1, null],
            ["animate", "gentle_life", 110, "done", 0.84, 13, NOUR, 1, null],
            ["stage", "contemporary", 120, "refused", 0, 8, JAD, 0, "Higgsfield refused the picture: it shows people's faces."],
            ["relight", "overcast", 125, "done", 0.18, 3, JAD, 0, null],
        ];
        let made = 0;
        for (const [kind, preset, index, status, cost, ago, by, byProton, error] of jobs) {
            const source = photos[index % photos.length];
            const video = kind === "animate" || kind === "transition";
            const created = at(day(-ago), 11), finished = at(day(-ago), 11, 4);
            sql(`INSERT INTO social_generations (submit_key, kind, status, source_asset_id, preset, duration_seconds, endpoint_id, external_request_id, estimate_usd, cost_usd, error, requested_by_id, by_proton, created_at, submitted_at, finished_at, plan_run_id)
                 VALUES (${q(randomUUID())}, ${q(kind)}, ${q(status)}, ${source.id}, ${q(preset)}, ${video ? 5 : "NULL"}, ${q(video ? "kling-video/v3.0/std/image-to-video" : "alibaba/qwen-image-3/edit")},
                         ${q(`hf-${randomUUID().slice(0, 18)}`)}, ${video ? 0.84 : 0.18}, ${cost}, ${q(error)}, ${by}, ${byProton}, ${q(created)}, ${q(at(day(-ago), 11, 1))}, ${q(finished)}, ${byProton ? run : "NULL"});`);
            if (status === "done") {
                // what it made: a library item of its own, with the source's (or a video's) files
                const from = video ? videos[made % Math.max(1, videos.length)] : source;
                if (from) {
                    const label = { golden_hour: "golden hour", dusk: "dusk", night: "night", overcast: "overcast", warm_minimal: "staged, warm minimal", mediterranean: "staged, Mediterranean", contemporary: "staged", push_in: "push in", orbit: "orbit", gentle_life: "gentle movement" }[preset];
                    sql(`INSERT INTO social_assets (kind, status, source, source_ref, name, content_type, original_bytes, stored_bytes, width, height, original_key, working_key, working_content_type, thumb_key, uploaded_by_id, created_at, project_id, duration_ms, note)
                         SELECT kind, status, 'generated', (SELECT MAX(id) FROM social_generations), ${q(`${source.name} (${label})`)}, content_type, original_bytes, stored_bytes, width, height, original_key, working_key, working_content_type, thumb_key, ${by}, ${q(finished)}, project_id, duration_ms, 'Made with Higgsfield'
                         FROM social_assets WHERE id=${from.id};
                         UPDATE social_generations SET result_asset_id=LAST_INSERT_ID() WHERE id=(SELECT id FROM (SELECT MAX(id) id FROM social_generations) m);`);
                }
            }
            made++;
        }
        return `${made} jobs, 1 plan run`;
    });
}
