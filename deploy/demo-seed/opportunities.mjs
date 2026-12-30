// The opportunity board: twelve made-up opportunities in every stage, some late, from the leads, enquiries and ad leads
// the demo already has and a few added by hand. Each is made and moved through the API, so the board's rules hold, and
// its history is then dated back with SQL. Runs after leads and social, whose records it starts from.
import { as, at, day, q, rows, sql, step } from "./lib.mjs";

const KARIM = 1;

// from: the record it was made from (a lead by its organisation, an enquiry by its email, an ad lead by its status), or by hand.
// mine: Karim's; the others go to someone else who can see the board, when the demo has anyone.
// happened: [days ago, what, with], oldest first; the first is what it was added with.
const OPPORTUNITIES = [
    {
        from: { lead: "Diriyah Hospitality Development" }, mine: true,
        details: { name: "Boutique hotel, Diriyah", organisation: "Diriyah Hospitality Development", service: "architecture", market: "SA", city: "Riyadh" },
        happened: [
            [8, "add", { nextStep: { text: "Ask for the competition brief", on: day(-7) } }],
            [7, "move", { stage: "contacted", note: "Registered on their portal and asked for the brief." }],
            [7, "contact", { name: "Faisal Al Otaibi", role: "Development director", email: "faisal.alotaibi@example.com", phone: "+966 55 010 2030" }],
            [5, "move", { stage: "meeting", note: "Briefing call with their design office: 60 keys, a courtyard restaurant open to the public." }],
            [2, "move", { stage: "proposal", note: "Concept and fee schedule agreed inside the studio.", nextStep: { text: "Last review of the drawings before they go in", on: day(3) } }],
        ],
    },
    {
        from: { lead: "Jeddah Waterfront Company" }, mine: true,
        details: { name: "Restaurant pavilions, Jeddah corniche", organisation: "Jeddah Waterfront Company", service: "architecture", market: "SA", city: "Jeddah" },
        happened: [
            [18, "add", { stage: "contacted", nextStep: { text: "Call them about the bid documents", on: day(-17) } }],
            [17, "note", { text: "They sent the bid documents.", contactMade: true }],
            [13, "move", { stage: "meeting", note: "Met on site: four pavilions, one contractor for all of them." }],
            [6, "move", { stage: "proposal", note: "Bid sent through their portal.", nextStep: { text: "Ask whether we are on the shortlist", on: day(-3) } }],
        ],
    },
    {
        from: { lead: "Accra International Academy" }, mine: true,
        details: { name: "Secondary school campus, Accra", organisation: "Accra International Academy", service: "architecture", market: "GH", city: "Accra" },
        happened: [
            [11, "add", {}],
            [10, "move", { stage: "contacted", note: "Sent our school work and asked about local registration." }],
            [10, "contact", { name: "Ama Boateng", role: "Head of facilities", email: "ama.boateng@example.com" }],
            [4, "move", { stage: "meeting", note: "They want a local partner on the team.", nextStep: { text: "Agree the split of work with the local partner", on: day(6) } }],
        ],
    },
    {
        from: { lead: "Meridian Gulf Properties" },
        details: { name: "Villa cluster, phase 4, Dubai", organisation: "Meridian Gulf Properties", service: "architecture", market: "AE", city: "Dubai" },
        happened: [
            [5, "add", {}],
            [3, "move", { stage: "contacted", note: "Congratulated them on phase 4 and asked when they choose the team.", nextStep: { text: "Propose a meeting for the first week of the quarter", on: day(1) } }],
        ],
    },
    {
        from: { lead: "Qatar Wellness Group" }, mine: true,
        details: { name: "Three wellness clubs, Doha", organisation: "Qatar Wellness Group", service: "interior", market: "QA", city: "Doha" },
        happened: [[4, "add", {}], [4, "note", { text: "Close to our clinic work. Find out who runs their projects before writing." }]],
    },
    {
        from: { enquiry: "omar.khatib@example.com" },
        details: { name: "Boutique hotel, Ras Al Khaimah", organisation: "Omar Khatib", service: "architecture", market: "AE", city: "Ras Al Khaimah" },
        happened: [
            [40, "add", { nextStep: { text: "Call back about the plot", on: day(-39) } }],
            [39, "move", { stage: "contacted", note: "About 40 keys, the plot is bought." }],
            [20, "move", { stage: "meeting", note: "Showed two hotels we designed. They asked for a fee.", nextStep: { text: "Send the fee proposal", on: day(-6) } }],
        ],
    },
    {
        from: { enquiry: "rania.youssef@example.com" },
        details: { name: "Restaurant interior, Mar Mikhael", organisation: "Rania Youssef", service: "interior", market: "LB", city: "Beirut" },
        happened: [[1, "add", { nextStep: { text: "Call to book a visit to the restaurant", on: day(0) } }]],
    },
    {
        from: { adLead: "contacted" }, mine: true,
        details: { name: "Family villa", service: "architecture" },
        happened: [
            [6, "add", { stage: "contacted", nextStep: { text: "Send the company profile", on: day(-5) } }],
            [5, "note", { text: "Profile sent. They choose the plot next month.", contactMade: true }],
            [5, "next", { text: "Ask whether the plot is bought", on: day(14) }],
        ],
    },
    {
        mine: true,
        details: {
            name: "Rooftop restaurant interior, Diriyah", organisation: "Diriyah Hospitality Development", service: "interior", market: "SA", city: "Riyadh",
            source: "referral", introducedBy: "Riyadh Care Clinics",
        },
        happened: [[3, "add", { nextStep: { text: "Wait for the hotel competition, then ask about the restaurant", on: day(24) } }]],
    },
    {
        from: { lead: "Riyadh Care Clinics" }, mine: true,
        details: { name: "Clinic interiors, Riyadh", organisation: "Riyadh Care Clinics", service: "interior", market: "SA", city: "Riyadh" },
        happened: [
            [33, "add", {}],
            [32, "move", { stage: "contacted", note: "Called their projects office." }],
            [28, "move", { stage: "meeting", note: "Five branches, the first one in Riyadh." }],
            [22, "move", { stage: "proposal", note: "Proposal sent for the first branch." }],
            [12, "win", {}],
        ],
    },
    {
        from: { enquiry: "lea.sfeir@example.com" }, mine: true,
        details: { name: "Apartment renovation, Achrafieh", organisation: "Lea Sfeir", service: "interior", market: "LB", city: "Beirut" },
        happened: [
            [32, "add", {}],
            [31, "move", { stage: "contacted", note: "Sent our interiors portfolio." }],
            [24, "move", { stage: "proposal", note: "Fee sent for the whole apartment." }],
            [14, "move", { stage: "lost", lostReason: "price", note: "They went with a contractor who does the drawings too." }],
        ],
    },
    {
        details: {
            name: "Tower lobby, Abu Dhabi", organisation: "Al Reem Holdings", service: "interior", market: "AE", city: "Abu Dhabi",
            source: "partner", introducedBy: "The facade engineers on the same tower",
        },
        happened: [
            [16, "add", { stage: "contacted" }],
            [9, "move", { stage: "lost", lostReason: "architect_appointed", note: "The tower's own architect is doing the lobby." }],
        ],
    },
];

/** The record an opportunity is made from, as the API takes it; null when the demo doesn't have it. */
function recordOf({ lead, enquiry, adLead } = {}) {
    if (lead) {
        const found = rows(`SELECT id, client_id FROM leads WHERE organisation=${q(lead)} ORDER BY id LIMIT 1`)[0];
        return found ? { with: { leadId: Number(found.id) }, clientId: Number(found.client_id) || null } : null;
    }
    if (enquiry) {
        const found = rows(`SELECT id FROM website_enquiries WHERE email=${q(enquiry)} ORDER BY id LIMIT 1`)[0];
        return found ? { with: { websiteEnquiryId: Number(found.id) } } : null;
    }
    if (adLead) {
        const found = rows(`SELECT id, full_name FROM social_leads WHERE status=${q(adLead)} AND client_id IS NULL AND full_name IS NOT NULL ORDER BY id LIMIT 1`)[0];
        return found ? { with: { socialLeadId: Number(found.id) }, person: found.full_name } : null;
    }
    return { with: {} };
}

/** What each word in `happened` asks of the API. Each answers with the opportunity as it now is. */
const CALLS = {
    move: (who, id, body) => who.post(`/opportunities/${id}/move`, body),
    note: (who, id, body) => who.post(`/opportunities/${id}/notes`, body),
    contact: (who, id, body) => who.put(`/opportunities/${id}/contact`, body),
    next: (who, id, body) => who.patch(`/opportunities/${id}`, { nextStep: body }),
    win: (who, id, body) => who.post(`/opportunities/${id}/win`, body),
};

export async function seedOpportunities() {
    const karim = await as(KARIM);

    await step("Lead Search: the opportunity board", async () => {
        const have = new Set(rows("SELECT name FROM opportunities").map((r) => r.name));
        const owners = (await karim.get("/opportunities/owners")).items.map((p) => p.id);
        const other = owners.find((id) => id !== KARIM) ?? KARIM;
        const missing = [];
        let made = 0;

        for (const { from, mine, details, happened } of OPPORTUNITIES) {
            if (have.has(details.name)) continue;
            const record = recordOf(from);
            if (!record) {
                missing.push(details.name);
                continue;
            }

            let id = null;
            const dated = new Map(); // each line of the history, and when it happened
            const moved = { since: null, closed: null };
            for (const [i, [ago, what, body]] of happened.entries()) {
                const when = at(day(-ago), 10 + (i % 7), 10);
                const now = what === "add"
                    ? await karim.post("/opportunities", { details: { organisation: record.person, ...details }, ...record.with, ownerId: mine ? KARIM : other, ...body })
                    : await CALLS[what](karim, id, what === "win" ? { clientId: record.clientId } : body);
                id = now.summary.id;
                for (const line of now.history) if (!dated.has(line.id)) dated.set(line.id, when);
                if (what === "add" || body.stage || what === "win") moved.since = when;
                if (what === "win" || body.stage === "lost") moved.closed = when;
            }

            const lines = [...dated], [, first] = lines[0], [, last] = lines.at(-1);
            sql(`${lines.map(([line, when]) => `UPDATE opportunity_events SET created_at=${q(when)} WHERE id=${line};`).join("\n")}
                 UPDATE opportunities SET created_at=${q(first)}, updated_at=${q(last)}, stage_since=${q(moved.since)}, closed_at=${q(moved.closed)} WHERE id=${id};
                 ${record.with.leadId ? `UPDATE leads SET decided_at=${q(first)}, updated_at=${q(first)} WHERE id=${record.with.leadId} AND decided_at > ${q(first)};` : ""}`);
            made++;
        }

        if (!made && !missing.length) return "already";
        return `${made} opportunities${missing.length ? `; nothing to make these from: ${missing.join(", ")}` : ""}`;
    });
}
