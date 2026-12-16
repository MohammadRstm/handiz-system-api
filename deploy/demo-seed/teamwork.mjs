// How the studio works together: chats (each team's, a group, direct ones and announcements, with unread messages and a
// mention left for Karim and Lina), meetings coming up (made through the API, so people are invited) and notes on the
// recent ones, comments on logged hours and on project files, and the website's social links.
import { as, at, day, q, rows, sql, step } from "./lib.mjs";

const KARIM = 1, LINA = 12, PAU = 14;
const DESIGN_ADMINS = [LINA, PAU];
const TEAM = { 12: [15, 16, 17, 18, 19, 20], 13: [21, 22], 14: [24], 15: [23], 16: [] };

/** Inserts a conversation's messages ([days ago, hour, sender, body, mentioned?]) and returns their ids in order. */
function post(conversation, messages) {
    sql(`INSERT INTO messages (conversation_id, sender_id, body, kind, created_at) VALUES ${messages.map(([ago, hour, sender, body]) =>
        `(${conversation}, ${sender}, ${q(body)}, 'text', ${q(at(day(-ago), hour, (sender * 7) % 60))})`).join(",")};`);
    const ids = rows(`SELECT id FROM messages WHERE conversation_id=${conversation} ORDER BY id DESC LIMIT ${messages.length}`).map((r) => r.id).reverse();
    messages.forEach(([, , , , mentioned], i) => { if (mentioned) sql(`INSERT INTO message_mentions (message_id, user_id) VALUES (${ids[i]}, ${mentioned});`); });
    return ids;
}

/** Marks a chat read up to `upTo` (a message id) for these people. */
function read(conversation, people, upTo) {
    if (!people.length || !upTo) return;
    sql(`INSERT INTO conversation_reads (user_id, conversation_id, last_read_message_id, last_delivered_message_id, updated_at) VALUES
         ${people.map((p) => `(${p}, ${conversation}, ${upTo}, ${upTo}, NOW(3))`).join(",")}
         ON DUPLICATE KEY UPDATE last_read_message_id=VALUES(last_read_message_id), last_delivered_message_id=VALUES(last_delivered_message_id);`);
}

function conversation(values) {
    const cols = Object.keys(values);
    sql(`INSERT INTO conversations (${cols.join(", ")}, created_at) VALUES (${cols.map((c) => q(values[c])).join(", ")}, ${q(at(day(-60), 9))});`);
    return rows(`SELECT MAX(id) id FROM conversations`)[0].id;
}

export async function seedTeamwork() {
    const karim = await as(KARIM);
    const lina = await as(LINA);

    await step("Teamwork: chats", async () => {
        if (rows("SELECT id FROM messages LIMIT 1").length) return "already";
        const everyone = rows("SELECT id FROM users WHERE status='active'").map((r) => Number(r.id));

        // announcements, read by everyone but the last one
        const announcements = post(1, [
            [20, 9, KARIM, "Welcome to Hourline, everyone. From today hours, projects and chats all live here: ask Proton if you can't find something."],
            [9, 10, KARIM, "The studio closes on 25 December and 1 January. Enjoy the holidays and please log your hours before you leave."],
            [1, 9, KARIM, "Great news: Atlas Leisure confirmed the hotel wing at Gem Lake Park. Thank you all for the push on the canopy."],
        ]);
        read(1, everyone, announcements[1]);
        sql(`INSERT INTO message_reads (message_id, user_id, read_at) VALUES ${everyone.flatMap((u) => announcements.slice(0, 2).map((m, i) => `(${m}, ${u}, ${q(at(day(i ? -9 : -20), 12))})`)).join(",")};`);

        // each team's chat
        const teamChats = {
            12: [
                [6, 9, LINA, "Reminder: ZS House construction set goes to the client on Friday. Clara, can you take the kitchen details?"],
                [6, 10, 18, "On it. I'll have them by Thursday noon for a check."],
                [4, 15, 15, "The structural grid for the Gem Lake Park canopy changed again: I've updated the sections, please don't use rev B."],
                [3, 11, 16, "@Rami where is the latest canopy model? I need it for the lobby sections.", 15],
                [3, 11, 15, "On the server, GLP/03-Models/canopy-rev-C. Shout if anything is off."],
                [1, 17, 17, "HHPM Villa ground floor rev C is issued. Elena has the facade board."],
                [0, 10, 15, "@Lina can we move the ANATOMA sun study review to Thursday? The roof model needs one more day.", LINA],
                [0, 11, 19, "AQA Riyadh punch list is down to 6 items. Photos are in the project files."],
            ],
            13: [
                [5, 10, 21, "Samples for the HHPM Villa majlis arrived: the travertine is warmer than the photos, I like it."],
                [5, 11, 22, "Can we use the same oak for the ZS House kitchen? It would save a week on the order."],
                [2, 16, LINA, "Yes for the oak. Please send the joiner the revised drawings first."],
                [0, 12, 21, "Ripple lighting concept is ready for review."],
            ],
            14: [
                [4, 18, 24, "Rendering the AQA piazza at dusk tonight, the farm will be busy until morning."],
                [2, 9, LINA, "The dusk view is beautiful. Can we get one more from the restaurant terrace?"],
                [1, 19, 24, "Terrace view rendering now. Also started the ANATOMA pavilions for the sun study."],
            ],
            15: [
                [3, 14, 23, "Ran the solar analysis for ANATOMA: the west pavilions need deeper overhangs, about 1.2 m."],
                [1, 10, LINA, "Great work. Share the diagrams with Rami for the roof model please."],
            ],
            16: [
                [7, 9, PAU, "Invoices for stage 3 are out for HHPM Villa and ZS House."],
                [4, 12, LINA, "Al Hamdan still hasn't paid the October invoice. Karim will call them this week."],
                [2, 10, PAU, "New plotter is installed in the drawing room, please use it for A1 sets only."],
                [0, 9, PAU, "Year-end: I need everyone's leave requests for January by Friday."],
            ],
        };
        for (const [team, messages] of Object.entries(teamChats)) {
            const chat = conversation({ type: "group", domain_code: "design", team_id: Number(team) });
            const ids = post(chat, messages);
            const members = [...TEAM[team], ...DESIGN_ADMINS, KARIM];
            // everyone has read it all, but Lina has the last two of Architecture and Karim the last of Studio Management unread
            read(chat, members.filter((m) => !(team === "12" && m === LINA) && !(team === "16" && m === KARIM)), ids.at(-1));
            if (team === "12") read(chat, [LINA], ids.at(-3));
            if (team === "16") read(chat, [KARIM], ids.at(-2));
        }

        // a group Karim made for the Gulf projects
        const gulf = conversation({ type: "custom_group", name: "Gulf projects" });
        const gulfPeople = [KARIM, LINA, PAU, 15, 24];
        sql(`INSERT INTO conversation_members (conversation_id, user_id, added_at) VALUES ${gulfPeople.map((u) => `(${gulf}, ${u}, ${q(at(day(-30), 9))})`).join(",")};
             INSERT INTO messages (conversation_id, sender_id, body, kind, created_at) VALUES (${gulf}, ${KARIM}, 'created the group “Gulf projects”', 'group_event', ${q(at(day(-30), 9))});`);
        const gulfIds = post(gulf, [
            [10, 10, KARIM, "Faisal Al Hamdan wants the HHPM landscape options in Riyadh on the 22nd. Who can travel?"],
            [10, 11, 15, "I can go, the ANATOMA roofs will be done by then."],
            [8, 9, 24, "I'll prepare three landscape renders: oasis, desert garden and courtyard."],
            [2, 14, LINA, "@Karim Atlas Leisure asked for the revised fee for the hotel wing. Pau has the numbers.", KARIM],
            [0, 16, PAU, "Fee proposal is in your inbox, Karim. 6% up on the original for the canopy redesign."],
        ]);
        read(gulf, gulfPeople.filter((p) => p !== KARIM), gulfIds.at(-1));
        read(gulf, [KARIM], gulfIds.at(-3));

        // direct chats
        const direct = [
            [LINA, KARIM, [[3, 17, LINA, "Can we talk about hiring a second visualiser? Aoife is fully booked until March."], [3, 18, KARIM, "Yes, let's discuss on Monday. Check the budget with Pau first."]], true],
            [PAU, KARIM, [[1, 11, PAU, "The insurance renewal quote came in 8% higher. Want me to ask for other quotes?"], [0, 15, PAU, "Also: Marc asked for a salary advance, it's waiting for you."]], false],
            [LINA, 18, [[2, 12, LINA, "Clara, great job on the ZS kitchen details. One comment on the tall units: see the drawing notes."], [2, 13, 18, "Thanks! I'll fix it today."]], true],
            [LINA, 22, [[4, 10, LINA, "Joud, you have room this month: can you take the Gem Lake Park lobby furniture schedule?"], [4, 11, 22, "Sure, happy to. I'll start tomorrow."]], true],
        ];
        for (const [a, b, messages, allRead] of direct) {
            const chat = conversation({ type: "dm", dm_user_low_id: Math.min(a, b), dm_user_high_id: Math.max(a, b) });
            const ids = post(chat, messages);
            read(chat, [messages[0][2]], ids.at(-1));
            read(chat, [messages[0][2] === a ? b : a], allRead ? ids.at(-1) : ids.at(-1) - 2);
        }
        return "announcements, 5 team chats, a group and 4 direct chats";
    });

    await step("Teamwork: meetings coming up", async () => {
        const iso = (d, h, m = 0) => { const t = new Date(`${d}T00:00:00Z`); t.setUTCHours(h - 2, m); return t.toISOString(); };
        const plan = [
            [2, 1, 10, "Kitchen and joinery review", "Clara presents the kitchen details; decide the oak with the client.", [18, 21]],
            [6, 2, 11, "Canopy coordination with the structural engineer", "Agree the grid before the construction documents.", [15, 16]],
            [16, 3, 14, "Sun study review", "Pavilion roofs and overhangs: go through Tariq's analysis.", [15, 23, 24]],
            [3, 6, 10, "Landscape options with the client (Riyadh)", "Three options: oasis, desert garden, courtyard.", [15, 24]],
            [9, 7, 15, "Lighting concept review", "Elena presents the lighting concept for the dining room.", [21, 19]],
            [8, 8, 11, "Handover walk-through", "Final punch list items before the opening.", [19]],
        ];
        let added = 0;
        for (const [project, ago, hour, topic, description, attendees] of plan) {
            if (rows(`SELECT id FROM project_meetings WHERE topic=${q(topic)} AND deleted_at IS NULL LIMIT 1`).length) continue;
            const d = day(ago);
            await lina.post(`/projects/${project}/meetings`, { startsAt: iso(d, hour), endsAt: iso(d, hour + 1), topic, description, attendeeIds: attendees });
            added++;
        }
        return `${added} meetings`;
    });

    await step("Teamwork: notes on recent meetings", async () => {
        if (rows("SELECT id FROM project_meetings WHERE notes IS NOT NULL LIMIT 1").length) return "already";
        const notes = {
            7: "Client happy with the pool pavilion. Decisions: oak for the kitchen, terrazzo for the bathrooms. Actions: Clara to send the kitchen details by Friday; Lina to confirm the joiner's lead time.",
            11: "Facade materials agreed: travertine with bronze frames. The client asked for three landscape options for the next meeting in Riyadh. Actions: Aoife to render the options; Rami to travel on the 22nd.",
            21: "Structural engineer will send comments on the canopy by Thursday. Grid moves 600 mm east. Actions: Rami to update the sections; Sofia to adjust the lobby.",
            28: "Punch list down to 6 items: paving joints, two light fittings, signage. Opening date confirmed for 18 December.",
            32: "Signage concept approved. Lighting needs a warmer tone in the dining room. Actions: Elena to revise the lighting concept.",
            31: "Concept presented to Ripple's founders. They loved the kitchen as a stage; asked for a cost check on the terrazzo.",
            27: "Client approved the piazza design and the water feature. Restaurant fit-out to follow.",
        };
        for (const [id, text] of Object.entries(notes)) {
            sql(`UPDATE project_meetings SET notes=${q(text)}, notes_updated_at=DATE_ADD(ends_at, INTERVAL 2 HOUR), notes_updated_by_id=${LINA} WHERE id=${id};`);
        }
        return `${Object.keys(notes).length} meetings`;
    });

    await step("Teamwork: comments on logged hours", async () => {
        if (rows("SELECT id FROM work_entry_comments LIMIT 1").length) return "already";
        const entries = rows(`SELECT MAX(id) id, user_id FROM work_entries WHERE started_at >= ${q(day(-12))} AND user_id IN (15,16,18,20,22,24) GROUP BY user_id ORDER BY user_id`);
        const words = {
            15: "Good progress on the canopy. Please log the structural coordination separately next time.",
            16: "Nice work on the lobby. Was this within the original scope?",
            18: "Great kitchen details: the client loved them.",
            20: "Can you add which drawings you worked on? It helps for the invoice.",
            22: "Thanks for taking the furniture schedule.",
            24: "Beautiful render. Let's keep this view for the website.",
        };
        const values = entries.map((e) => `(${e.id}, ${LINA}, ${q(words[e.user_id])}, 0, ${q(at(day(-2), 17))})`);
        sql(`INSERT INTO work_entry_comments (work_entry_id, author_id, body, sent_to_group, created_at) VALUES ${values.join(",")};`);
        return `${values.length} comments`;
    });

    await step("Teamwork: comments on project files", async () => {
        if (rows("SELECT id FROM project_file_comments LIMIT 1").length) return "already";
        const items = rows(`SELECT id, project_id, title FROM portal_items WHERE file_id IS NOT NULL AND removed_at IS NULL AND project_id IN (2,3,6,9) ORDER BY project_id, id`);
        const byProject = {};
        for (const it of items) (byProject[it.project_id] ??= []).push(it);
        const plan = [
            [2, 0, 18, "Kitchen elevation updated with the client's tall units.", 3, null],
            [2, 0, LINA, "Check the oven housing depth against the appliance spec.", 2, [18, 1]],
            [3, 0, 21, "Travertine sample photo: warmer than the brochure.", 5, null],
            [3, 1, KARIM, "Can we show this one to Faisal in Riyadh?", 4, null],
            [6, 0, 15, "Canopy section, rev C: replaces rev B.", 3, null],
            [6, 0, 16, "The lobby ceiling clashes with the new beam at grid 4.", 2, null],
            [9, 0, 21, "Lighting concept board for the dining room.", 1, null],
        ];
        let added = 0;
        for (const [project, index, author, body, ago, fixed] of plan) {
            const item = (byProject[project] ?? [])[index];
            if (!item) continue;
            sql(`INSERT INTO project_file_comments (project_id, item_id, author_id, body, created_at, fixed_at, fixed_by_id)
                 VALUES (${project}, ${item.id}, ${author}, ${q(body)}, ${q(at(day(-ago), 12))}, ${fixed ? q(at(day(-fixed[1]), 10)) : "NULL"}, ${fixed ? fixed[0] : "NULL"});`);
            added++;
        }
        return `${added} comments`;
    });

    await step("Website: social links", async () => {
        if (rows("SELECT COUNT(*) n FROM website_social_links")[0].n > 1) return "already";
        for (const [label, url] of [["Facebook", "https://www.facebook.com/builtbyassociativedata"], ["LinkedIn", "https://www.linkedin.com/company/built-by-associative-data"], ["Behance", "https://www.behance.net/builtbyassociativedata"]]) {
            await karim.post("/website/social-links", { label, url });
        }
        return "3 added";
    });
}
