// December's logged hours. The lead's hours stop on 27 November, so without these every dashboard's "this week" is
// empty and everyone reads as not logging. Each designer logs through the API as themselves (so overtime and every
// figure come out as the app works them out), with a load of their own: a few overloaded, most steady, two with room.
import { as, day, isWeekday, rows, step, TODAY } from "./lib.mjs";

/** An ISO time in UTC from a company-time (Beirut, UTC+2) day and hour. */
const iso = (dayKey, hour, minute = 0) => {
    const d = new Date(`${dayKey}T00:00:00Z`);
    d.setUTCHours(hour - 2, minute);
    return d.toISOString();
};

const WORK = {
    2: ["ZS House: kitchen and pool pavilion details", "ZS House: client comments on the stair", "ZS House: construction document set"],
    3: ["HHPM Villa: facade materials", "HHPM Villa: landscape and terraces", "HHPM Villa: ground floor plan revision"],
    6: ["Gem Lake Park: hotel wing massing", "Gem Lake Park: canopy and structural grid", "Gem Lake Park: lobby interiors"],
    8: ["AQA Riyadh: piazza paving and water", "AQA Riyadh: restaurant fit-out details", "AQA Riyadh: punch list follow-up"],
    9: ["Ripple: kitchen layout with MEP", "Ripple: signage and wayfinding", "Ripple: lighting concept"],
    16: ["ANATOMA: pavilion roof study", "ANATOMA: site model and sun study", "ANATOMA: permit drawings"],
};

// [person, the projects they work on, day shape: [start hour, blocks of [hours, gap after]]]
// heavy: long days past 17:00 on many projects; light: short days, little on.
const PEOPLE = [
    { id: 15, projects: [2, 6, 3, 16], day: [9, [[3.5, 1], [3, 0.25], [2.5, 0]]] },    // Rami: ~9h, 4 projects
    { id: 16, projects: [6, 2, 9], day: [9, [[4, 1], [3.5, 0.25], [1.5, 0]]] },        // Sofia: ~9h
    { id: 24, projects: [8, 6, 16, 3], day: [9, [[4, 1], [4, 0.5], [2, 0]]] },         // Aoife: ~10h of renders
    { id: 17, projects: [3, 16], day: [9, [[4, 1], [3, 0]]] },                          // Hadi: steady
    { id: 18, projects: [2, 9], day: [9, [[4, 1], [3, 0]]] },                           // Clara: steady
    { id: 19, projects: [8, 9], day: [9, [[4, 1], [3, 0]]] },                           // Omar: steady
    { id: 21, projects: [3, 2, 9], day: [9, [[4, 1], [3.5, 0]]] },                      // Elena: steady+
    { id: 23, projects: [6, 9], day: [9, [[4, 1], [3, 0]]] },                           // Tariq: steady
    { id: 20, projects: [16], day: [9, [[3, 1], [1, 0]]] },                             // Marc: light, has room
    { id: 22, projects: [9], day: [10, [[3, 0]]] },                                     // Joud: light, has room
];

export async function seedHours() {
    const first = `${TODAY.slice(0, 7)}-01`;
    const days = [];
    for (let d = first; d <= TODAY; d = day(1, d)) if (isWeekday(d)) days.push(d);

    for (const person of PEOPLE) {
        await step(`Hours: December for person ${person.id}`, async () => {
            if (rows(`SELECT id FROM work_entries WHERE user_id=${person.id} AND started_at >= '${first}' LIMIT 1`).length) return "already";
            const me = await as(person.id);
            let count = 0;
            for (const [i, d] of days.entries()) {
                // today only the morning has been worked
                const blocks = d === TODAY ? person.day[1].slice(0, 1) : person.day[1];
                let hour = person.day[0];
                for (const [j, [length, gap]] of blocks.entries()) {
                    const project = person.projects[(i + j) % person.projects.length];
                    const texts = WORK[project];
                    const start = hour, end = hour + length;
                    await me.post("/work-entries", {
                        projectId: project,
                        description: texts[(i + j) % texts.length],
                        startedAt: iso(d, Math.floor(start), Math.round((start % 1) * 60)),
                        endedAt: iso(d, Math.floor(end), Math.round((end % 1) * 60)),
                    });
                    hour = end + gap;
                    count++;
                }
            }
            return `${count} entries`;
        });
    }
}
