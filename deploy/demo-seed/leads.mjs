// Lead Search: what past searches found (inserted: a real search spends on Exa and Claude). Three searches and a deeper
// look on one lead, each with what it cost, and the leads with the quotes that back them, some shortlisted, some
// dismissed, one already a client. Their links are on example domains, so none points at a real organisation.
import { at, day, q, rows, sql, step } from "./lib.mjs";

const KARIM = 1;

// [url, organisation, description, service, market, city, language, stage, intent, label, reason, published (days ago), deadline (days ahead), score, status, note, client, evidence]
const LEADS = [
    ["https://tenders.example.com/sa/riyadh/boutique-hotel-design-competition", "Diriyah Hospitality Development", "Invited design competition for a 60-key boutique hotel near Diriyah, with a courtyard restaurant.", "architecture", "SA", "Riyadh", "en", "tender", "explicit", "qualified_explicit", "An open call for hotel architects, with a deadline.", 9, 24, 91.5, "shortlisted", "Matches AQA Riyadh and Al Shafa: prepare the credentials.", null,
        [["deadline", "Submissions close on 9 January 2027 at 14:00 Riyadh time."], ["intent", "We invite qualified architecture firms to submit design proposals."]]],
    ["https://news.example.org/ae/dubai/villa-cluster-jumeirah-golf-estates-phase-4", "Meridian Gulf Properties", "Developer announces a fourth phase of 24 villas and is appointing the design team in Q1.", "architecture", "AE", "Dubai", "en", "planning", "indirect", "qualified_indirect", "A developer starting a phase and naming designers soon; an existing client.", 6, null, 84.0, "new", null, 14,
        [["organisation", "Meridian Gulf Properties will appoint the design team for phase four in the first quarter."]]],
    ["https://forum.example.net/lb/batroun-plot-modern-villa-architect", null, "A family with a sea-view plot in Batroun is asking for architect recommendations for a modern villa.", "architecture", "LB", "Batroun", "ar", "idea", "explicit", "qualified_explicit", "A direct request for an architect, recent.", 3, null, 78.5, "new", null, null,
        [["intent", "بدنا مهندس معماري لفيلا حديثة على أرض بالبترون، مين بتنصحونا؟"]]],
    ["https://tenders.example.com/gh/accra/international-school-campus-expansion", "Accra International Academy", "Request for proposals for the masterplan and design of a new secondary campus, 12,000 m2.", "architecture", "GH", "Accra", "en", "tender", "explicit", "qualified_explicit", "School tender, matching ISF School.", 12, 31, 82.0, "shortlisted", "Pair with a local partner for registration.", null,
        [["deadline", "Proposals are due on 16 January 2027."], ["service", "Masterplanning and architectural design services for the new secondary campus."]]],
    ["https://news.example.org/qa/doha/wellness-club-west-bay-fit-out", "Qatar Wellness Group", "A wellness operator plans three clubs in Doha and is looking for an interior design partner.", "interior", "QA", "Doha", "en", "planning", "indirect", "qualified_indirect", "Expansion with a design partner to find; like MUV.", 15, null, 71.0, "new", null, null,
        [["intent", "The group is now looking for an interior design partner for the three new clubs."]]],
    ["https://forum.example.net/lb/achrafieh-apartment-renovation-interior", null, "Couple renovating a 180 m2 apartment in Achrafieh, asking who does full interior design.", "interior", "LB", "Beirut", "ar", "idea", "explicit", "qualified_explicit", "Direct request for interior design.", 5, null, 69.5, "new", null, null,
        [["intent", "عم دوّر على مهندس ديكور لشقة بالأشرفية، تصميم كامل مع تنفيذ."]]],
    ["https://tenders.example.com/sa/jeddah/waterfront-restaurant-pavilions", "Jeddah Waterfront Company", "Design and supervision of four restaurant pavilions on the corniche.", "architecture", "SA", "Jeddah", "en", "tender", "explicit", "qualified_explicit", "Pavilions on the water: close to ANATOMA.", 20, 12, 88.0, "shortlisted", "Lina to lead; Karim to call the client contact.", null,
        [["deadline", "Bids must be received by 28 December 2026."], ["service", "Architectural design and site supervision of four restaurant pavilions."]]],
    ["https://news.example.org/lb/byblos/heritage-house-hotel-conversion", "Byblos Heritage Hotels", "Owners of a 19th-century house plan to turn it into a 12-room hotel and have started looking for an architect.", "renovation", "LB", "Byblos", "en", "idea", "indirect", "prospect_only", "Early idea, no brief yet.", 30, null, 52.0, "new", null, null,
        [["description", "The family plans to convert the house into a small hotel of twelve rooms."]]],
    ["https://tenders.example.com/ae/abu-dhabi/office-tower-facade-retrofit", "Al Reem Holdings", "Facade retrofit of a 30-storey office tower.", "construction", "AE", "Abu Dhabi", "en", "tender", "explicit", "irrelevant", "Facade engineering only, not our work.", 18, 20, 22.0, "dismissed", "Not our field.", null,
        [["service", "Facade engineering and retrofit works for an existing tower."]]],
    ["https://news.example.org/sa/riyadh/clinic-chain-new-branches", "Riyadh Care Clinics", "A clinic chain is opening five branches in 2027 and tendering the interior design.", "interior", "SA", "Riyadh", "en", "planning", "explicit", "qualified_explicit", "Became the Riyadh clinic proposal.", 35, null, 80.0, "shortlisted", "Turned into a client after the enquiry.", 5,
        [["intent", "Riyadh Care Clinics is tendering the interior design of five new branches."]]],
    ["https://tenders.example.com/lb/beirut/public-library-competition-2026", "Municipality of Beirut", "Open competition for a neighbourhood library, closed in October.", "architecture", "LB", "Beirut", "en", "tender", "explicit", "expired", "The deadline has passed.", 70, -60, 40.0, "new", null, null,
        [["deadline", "The competition closed on 15 October 2026."]]],
    ["https://forum.example.net/om/muscat-family-compound-architect", null, "Looking for an architect for a family compound of three houses in Muscat.", "architecture", "OM", "Muscat", "en", "idea", "explicit", "qualified_explicit", "Direct request; a new market for us.", 8, null, 66.0, "new", null, null,
        [["intent", "We are looking for an architect to design three family houses on one plot in Muscat."]]],
    ["https://news.example.org/gh/kumasi/hospital-extension-design", "Ashanti Health Trust", "Design of a 120-bed hospital extension; prequalification opens in February.", "architecture", "GH", "Kumasi", "en", "planning", "explicit", "qualified_indirect", "Healthcare is new for us; worth a look.", 25, 60, 58.0, "dismissed", "Needs healthcare references we don't have.", null,
        [["deadline", "Prequalification documents will be issued in February 2027."]]],
];

const OBJECTIVE_BY_MARKET = { LB: 1, SA: null, AE: null, QA: null, OM: null, GH: null };

export async function seedLeads() {
    await step("Lead Search: searches, leads and what they cost", async () => {
        if (rows("SELECT id FROM leads LIMIT 1").length) return "already";
        for (const m of Object.keys(OBJECTIVE_BY_MARKET)) OBJECTIVE_BY_MARKET[m] = rows(`SELECT id FROM lead_objectives WHERE market=${q(m)} ORDER BY id LIMIT 1`)[0]?.id ?? 1;

        // three searches and their costs
        const runs = [[26, 24, 6, 180, 22, 9, 5, 6.84], [12, 30, 8, 214, 25, 11, 6, 7.95], [3, 18, 5, 146, 17, 7, 4, 5.2]];
        const runIds = [];
        for (const [ago, objectives, approachA, results, kept, checked, qualified, spent] of runs) {
            sql(`INSERT INTO lead_search_runs (kind, started_by_id, status, estimate_usd, cap_usd, spent_usd, objectives, approach_a, results, kept, checked, qualified, cancel_requested, queued_at, started_at, finished_at)
                 VALUES ('search', ${KARIM}, 'completed', ${(spent * 1.15).toFixed(2)}, 10, ${spent}, ${objectives}, ${approachA}, ${results}, ${kept}, ${checked}, ${qualified}, 0, ${q(at(day(-ago), 9))}, ${q(at(day(-ago), 9, 1))}, ${q(at(day(-ago), 9, 38))});`);
            const run = rows("SELECT MAX(id) id FROM lead_search_runs")[0].id;
            runIds.push(run);
            const exa = Math.round(spent * 0.35 * 100) / 100, claude = Math.round((spent - exa) * 100) / 100;
            sql(`INSERT INTO research_costs (service, provider, purpose, model, input_tokens, output_tokens, cache_read_tokens, cache_write_tokens, web_searches, web_fetches, units, cost_usd, estimated, search_id, occurred_at) VALUES
                 ('lead_search', 'exa', 'exa_search', NULL, 0, 0, 0, 0, 0, 0, ${objectives * 2}, ${exa}, 0, ${run}, ${q(at(day(-ago), 9, 12))}),
                 ('lead_search', 'anthropic', 'triage', 'claude-haiku-5-5', ${results * 900}, ${results * 120}, ${results * 400}, 2200, 0, 0, 0, ${Math.round(claude * 0.55 * 100) / 100}, 0, ${run}, ${q(at(day(-ago), 9, 25))}),
                 ('lead_search', 'anthropic', 'check', 'claude-sonnet-5-5', ${checked * 6000}, ${checked * 700}, 0, 0, ${checked * 2}, ${checked * 3}, 0, ${Math.round(claude * 0.45 * 100) / 100}, 0, ${run}, ${q(at(day(-ago), 9, 35))});`);
        }

        LEADS.forEach(([url, org, description, service, market, city, language, stage, intent, label, reason, published, deadline, score, status, note, client, evidence], i) => {
            const run = runIds[i % runIds.length];
            const found = at(day(-Math.min(published, 26) + (i % 2)), 9, 30);
            const key = url.replace(/^https?:\/\/(www\.)?/, "").replace(/\/$/, "").toLowerCase();
            const decided = status === "new" ? null : at(day(-Math.max(1, Math.floor(published / 2))), 16);
            sql(`INSERT INTO leads (url, url_key, url_hash, organisation, private_person, description, service, market, city, language, stage, intent, label, label_reason, published_on, date_source, deadline, score, status, client_id, client_match, note, decided_by_id, decided_at, checked_at, created_at, updated_at)
                 VALUES (${q(url)}, ${q(key)}, SHA2(${q(key)}, 256), ${q(org)}, ${org ? 0 : 1}, ${q(description)}, ${q(service)}, ${q(market)}, ${q(city)}, ${q(language)}, ${q(stage)}, ${q(intent)}, ${q(label)}, ${q(reason)},
                         ${q(day(-published))}, 'page', ${deadline === null ? "NULL" : q(day(deadline))}, ${score}, ${q(status)}, ${q(client)}, ${client ? "'existing'" : "NULL"}, ${q(note)}, ${decided ? KARIM : "NULL"}, ${q(decided)}, ${q(found)}, ${q(found)}, ${q(decided ?? found)});`);
            const lead = rows("SELECT MAX(id) id FROM leads")[0].id;
            sql(`INSERT INTO lead_hits (lead_id, run_id, objective_id, approach) VALUES (${lead}, ${run}, ${OBJECTIVE_BY_MARKET[market] ?? 1}, ${i % 3 ? "'exa_search'" : "'claude_search'"});
                 ${evidence.map(([field, quote]) => `INSERT INTO lead_evidence (lead_id, field, quote, page_url, confirmed, source, run_id, created_at) VALUES (${lead}, ${q(field)}, ${q(quote)}, ${q(url)}, 1, 'check', ${run}, ${q(found)});`).join("\n")}`);
        });

        // a deeper look Karim asked for on the Riyadh hotel competition
        const hotel = rows(`SELECT id FROM leads WHERE organisation='Diriyah Hospitality Development'`)[0].id;
        sql(`INSERT INTO lead_search_runs (kind, lead_id, started_by_id, status, estimate_usd, cap_usd, spent_usd, objectives, approach_a, results, kept, checked, qualified, cancel_requested, queued_at, started_at, finished_at)
             VALUES ('deeper_look', ${hotel}, ${KARIM}, 'completed', 0.7, 2, 0.62, 0, 0, 0, 0, 1, 1, 0, ${q(at(day(-2), 15))}, ${q(at(day(-2), 15, 1))}, ${q(at(day(-2), 15, 6))});
             INSERT INTO research_costs (service, provider, purpose, model, input_tokens, output_tokens, cache_read_tokens, cache_write_tokens, web_searches, web_fetches, units, cost_usd, estimated, search_id, occurred_at)
             VALUES ('lead_search', 'anthropic', 'deeper_look', 'claude-sonnet-5-5', 42000, 2600, 0, 0, 6, 8, 0, 0.62, 0, LAST_INSERT_ID(), ${q(at(day(-2), 15, 5))});
             UPDATE leads SET looked_into_at=${q(at(day(-2), 15, 6))}, deeper_look_note=${q("The competition is run by the developer's own design office. Three firms were invited in 2025 for a similar project; fees were around 6% of construction. The brief asks for a courtyard restaurant open to the public and a rooftop terrace. Contact: the development director, through the portal only.")} WHERE id=${hotel};`);
        return `${runs.length} searches, ${LEADS.length} leads, 1 deeper look`;
    });
}
