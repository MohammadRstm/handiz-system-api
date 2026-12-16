// Proton's own data: what the company tells it, what people asked it to keep track of, what it remembers, the work
// people handed out (which it reads and reports on), and a budget top-up. Its chats, changes with undo and offers are
// made afterwards by asking it real questions (chats.mjs), which needs the rest of the data first.
import { as, at, day, onServer, q, rows, sql, step, TODAY } from "./lib.mjs";

const KARIM = 1, LINA = 12;

const FACTS = [
    { text: "BAD. invoices design fees in stages: 30% on signing, 30% at schematic design, 30% at construction documents and 10% on handover.", audience: "everyone" },
    { text: "Every design project gets a site visit at least once a month; extra visits are agreed with the client first.", audience: "everyone", domain: "design" },
    { text: "The studio works Monday to Friday, 9:00 to 17:00 Beirut time, with a one-hour break.", audience: "everyone" },
    { text: "Clients in the Gulf are quoted in USD; Lebanese clients may pay part in LBP at the day's rate.", audience: "money" },
    { text: "Renderings for marketing need the client's written approval before they go on the website or social media.", audience: "everyone" },
    { text: "Al Hamdan Holdings prefers to meet in Riyadh and asks for a printed drawing set at each stage.", audience: "everyone", domain: "design" },
    { text: "Invoices are due 30 days after they are issued; after 45 days the Founding Partner calls the client himself.", audience: "money" },
    { text: "New projects start with a kick-off meeting within two weeks of signing, with the client and the project's lead architect.", audience: "everyone", domain: "design" },
];

const KARIM_NOTES = [
    "Karim reviews the company's cash every Monday morning and likes the forecast first.",
    "Karim prefers short answers as bullet points, with dates written like 16 Dec.",
    "Karim calls Gem Lake Park 'the Sahara project' and ANATOMA 'the pavilions'.",
    "Karim follows the Gulf clients himself: Al Hamdan Holdings, Atlas Leisure Group and Aqua Table Hospitality.",
    "Karim wants to hear about any invoice more than 30 days overdue before anything else.",
    "Karim plans to hire a second 3D visualiser in the first quarter of 2027.",
];

export async function seedProton() {
    const karim = await as(KARIM);

    await step("Proton: company facts", async () => {
        const existing = (await karim.get("/proton/company-facts")).facts ?? [];
        if (existing.length >= FACTS.length) return `already ${existing.length}`;
        let added = 0;
        for (const fact of FACTS) {
            if (existing.some((f) => f.text === fact.text)) continue;
            await karim.post("/proton/company-facts", fact);
            added++;
        }
        return `${added} added`;
    });

    await step("Proton: a budget top-up this month", async () => {
        const month = `${TODAY.slice(0, 7)}-01`;
        if (rows(`SELECT id FROM proton_budget_top_ups WHERE month=${q(month)}`).length) return "already";
        await karim.post("/proton/budget/top-ups", { amountUsd: 25, note: "Extra for the December client pitches" });
        return "added";
    });

    await step("Proton: follow-ups (promises, waiting on, reminders)", async () => {
        if (rows("SELECT id FROM proton_commitments LIMIT 1").length) return "already";
        const list = [
            // Karim's: two overdue so they show as late, the rest this week and next
            [KARIM, "reminder", "Call Al Hamdan Holdings about the HHPM Villa stage 3 invoice", at(day(-2), 10), 3, 3, null, "open", day(-6)],
            [KARIM, "waiting_on", "Signed variation from the Saade family for the ZS House pool pavilion", at(day(-1), 12), 2, 2, null, "open", day(-9)],
            [KARIM, "promise", "Send Atlas Leisure the revised fee proposal for the Gem Lake Park hotel wing", at(day(2), 11), 6, 6, null, "open", day(-3)],
            [KARIM, "reminder", "Check the January cash forecast with Pau before the partners' meeting", at(day(3), 9), null, null, 14, "open", day(-1)],
            [KARIM, "waiting_on", "Municipality comments on the ANATOMA pavilions permit", at(day(6), 10), 16, 1, null, "open", day(-5)],
            [KARIM, "promise", "Introduce Aqua Table Hospitality to our lighting consultant", at(day(5), 15), 8, 8, null, "open", day(-2)],
            [KARIM, "reminder", "Renew the studio's insurance before year end", at(day(10), 10), null, null, null, "open", day(-4)],
            [KARIM, "promise", "Share the Ripple moodboard with Siobhan Gallagher", at(day(-5), 14), 9, 9, null, "done", day(-12)],
            // Lina's
            [LINA, "waiting_on", "Structural engineer's comments on the Gem Lake Park canopy", at(day(1), 11), 6, 6, null, "open", day(-4)],
            [LINA, "promise", "Review Clara's ZS House kitchen details before they go to the client", at(day(2), 16), 2, 2, 18, "open", day(-2)],
            [LINA, "reminder", "Book the AQA Riyadh site visit for the first week of January", at(day(4), 10), 8, 8, null, "open", day(-1)],
            [LINA, "waiting_on", "MUV's decision on restarting the project after the hold", at(day(-3), 10), 5, 5, null, "open", day(-14)],
            [LINA, "promise", "Send the HHPM Villa landscape options to Faisal Al Hamdan", at(day(-6), 12), 3, 3, null, "done", day(-15)],
        ];
        const values = list.map(([user, kind, text, due, project, client, person, status, created]) =>
            `(${user}, ${q(kind)}, ${q(text)}, ${q(due)}, ${q(project)}, ${q(client)}, ${q(person)}, ${q(status)}, ${q(at(created, 9))}, ${status === "done" ? q(at(day(-4), 17)) : "NULL"}, NULL)`);
        sql(`INSERT INTO proton_commitments (user_id, kind, text, due_at, project_id, client_id, person_id, status, created_at, closed_at, last_raised_at) VALUES\n${values.join(",\n")};`);
        return `${list.length} added`;
    });

    await step("Proton: Lina's handed-out work", async () => {
        if (rows(`SELECT id FROM project_requirements WHERE created_by_id=${LINA} LIMIT 1`).length) return "already";
        // [project, text, deadline offset (null: none), assignee, done offset (null: open), created offset]
        const list = [
            [2, "Revise the ZS House kitchen joinery details after the client's comments", -4, 18, null, -12],
            [6, "Update the Gem Lake Park canopy sections with the structural grid", -2, 15, null, -10],
            [3, "Prepare the HHPM Villa facade material board for the client meeting", -1, 21, null, -8],
            [16, "Model the ANATOMA pavilion roofs for the sun study", 3, 23, null, -5],
            [8, "Render the AQA Riyadh piazza at dusk for the marketing set", 5, 24, null, -4],
            [9, "Coordinate the Ripple kitchen layout with the MEP consultant", 6, 19, null, -3],
            [2, "Check the ZS House pool pavilion drawings against the planning comments", null, 16, null, -2],
            [6, "Draft the Gem Lake Park lobby furniture schedule", null, 22, null, -1],
            [3, "Issue the HHPM Villa ground floor plan revision C", -9, 17, -7, -18],
            [16, "Send the ANATOMA site photos to the client", -6, 20, -6, -12],
            [9, "Finish the Ripple signage concept", -3, 21, -2, -14],
        ];
        for (const [project, text, deadline, assignee, done, created] of list) {
            const deadlineValue = deadline === null ? "NULL" : q(day(deadline));
            const doneAt = done === null ? "NULL" : q(at(day(done), 16));
            sql(`INSERT INTO project_requirements (project_id, text, deadline, is_done, done_at, done_by_id, auto_done, created_at, created_by_id, deleted_at)
                 VALUES (${project}, ${q(text)}, ${deadlineValue}, ${done === null ? 0 : 1}, ${doneAt}, ${done === null ? "NULL" : assignee}, 0, ${q(at(day(created), 10))}, ${LINA}, NULL);
                 INSERT INTO requirement_assignees (requirement_id, user_id) VALUES (LAST_INSERT_ID(), ${assignee});`);
        }
        return `${list.length} added`;
    });

    await step("Proton: Karim's memory notes", async () => {
        const path = "/app/App_Data/files/proton-memory/1.json";
        const existing = onServer(`docker exec id-indetails-api-1 sh -c 'cat ${path} 2>/dev/null || true'`).trim();
        if (existing) return "already";
        const ids = ["a2b7", "c4d9", "e6f3", "h8k2", "m3n5", "p7q4"];
        const file = { version: 1, notes: KARIM_NOTES.map((text, i) => ({ id: ids[i], text, savedAt: `${day(-10 + i)}T09:00:00Z` })) };
        onServer(`docker exec -i id-indetails-api-1 sh -c 'mkdir -p /app/App_Data/files/proton-memory && cat > ${path}'`, JSON.stringify(file, null, 2));
        return `${KARIM_NOTES.length} notes`;
    });

    await step("Proton: saved preferences (Remember this)", async () => {
        if (rows("SELECT id FROM proton_memories LIMIT 1").length) return "already";
        sql(`INSERT INTO proton_memories (user_id, text, created_at) VALUES
            (${LINA}, ${q("Lina wants project answers grouped by stage: concept, schematic, construction documents.")}, ${q(at(day(-8), 11))}),
            (${LINA}, ${q("Lina prefers hours shown per person, then per project.")}, ${q(at(day(-6), 15))}),
            (${KARIM}, ${q("Show money in USD with thousands as k, e.g. $23k.")}, ${q(at(day(-11), 9))});`);
        return "3 added";
    });
}
