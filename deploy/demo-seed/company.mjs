// The company area: running costs (overhead lines and one-offs), holidays, people's own working weeks, time off,
// excused hours, salary advances, project cost budgets, a reopened month and next year's cash book opening. The API
// can't date these back, so lines and history are dated back with SQL after the API made them, or inserted directly.
import { as, at, day, q, rows, sql, step, TODAY } from "./lib.mjs";

const KARIM = 1;

// [name, group, amount, since, [later amounts as [from, amount]]]
const OVERHEAD = [
    ["Studio rent, Gemmayze", 3, 4200, "2026-01-01", [["2026-07-01", 4500]]],
    ["Electricity and generator", 3, 640, "2026-01-01", [["2026-06-01", 780], ["2026-10-01", 690]]],
    ["Fibre internet and phone lines", 4, 230, "2026-01-01", []],
    ["Autodesk and Rhino licences", 1, 1350, "2026-01-01", [["2026-09-01", 1620]]],
    ["Adobe, Figma and Miro", 1, 210, "2026-01-01", []],
    ["Accounting and legal retainer", 6, 950, "2026-01-01", []],
    ["Professional indemnity insurance", 7, 420, "2026-01-01", []],
    ["Bank and transfer fees", 11, 75, "2026-01-01", []],
    ["Cleaning and office supplies", 8, 260, "2026-01-01", []],
    ["Instagram and LinkedIn promotion", 5, 300, "2026-04-01", [["2026-11-01", 450]]],
];

// [name, group, amount, day]; December's through the API, earlier ones directly
const ONE_OFFS = [
    ["New plotter for the drawing room", 9, 3100, "2026-09-14"],
    ["Architecture conference, Dubai (2 people)", 13, 2400, "2026-10-08"],
    ["Studio photo shoot for the website", 5, 950, "2026-11-12"],
    ["Model-making materials for ANATOMA", 8, 620, "2026-11-24"],
];
const DECEMBER_ONE_OFFS = [
    ["Laser printer replacement", 9, 1150, "2026-12-03"],
    ["Printed drawing sets for Al Hamdan Holdings", 8, 380, "2026-12-09"],
];

export async function seedCompany() {
    const karim = await as(KARIM);

    await step("Company: overhead lines, with their history", async () => {
        if (rows("SELECT id FROM overhead_items LIMIT 1").length) return "already";
        for (const [name, groupId, amount, since, changes] of OVERHEAD) {
            const made = await karim.post("/company/overhead", { name, groupId, currency: "USD", amount });
            const id = made.id ?? rows(`SELECT id FROM overhead_items WHERE name=${q(name)}`)[0].id;
            // the API starts a line this month: date it back, with its first amount, and add the raises since
            sql(`UPDATE overhead_items SET started_on=${q(since)} WHERE id=${id};
                 UPDATE overhead_amounts SET effective_from=${q(since)} WHERE overhead_item_id=${id};`);
            for (const [from, value] of changes) {
                sql(`INSERT INTO overhead_amounts (overhead_item_id, effective_from, amount, created_at, created_by_id)
                     VALUES (${id}, ${q(from)}, ${value}, ${q(at(from, 9))}, ${KARIM});`);
            }
        }
        return `${OVERHEAD.length} lines`;
    });

    await step("Company: one-off expenses", async () => {
        if (rows("SELECT id FROM one_off_expenses LIMIT 1").length) return "already";
        for (const [name, groupId, amount, spentOn] of DECEMBER_ONE_OFFS) {
            if (spentOn <= TODAY) await karim.post("/company/overhead/one-offs", { name, groupId, currency: "USD", amount, spentOn });
        }
        sql(ONE_OFFS.map(([name, group, amount, spentOn]) =>
            `INSERT INTO one_off_expenses (name, group_id, currency, amount, spent_on, created_at, created_by_id)
             VALUES (${q(name)}, ${group}, 'USD', ${amount}, ${q(spentOn)}, ${q(at(spentOn, 15))}, ${KARIM});`).join("\n"));
        return `${ONE_OFFS.length + DECEMBER_ONE_OFFS.length} one-offs`;
    });

    await step("Company: holidays", async () => {
        const existing = await karim.get(`/holidays?year=${TODAY.slice(0, 4)}`);
        const list = Array.isArray(existing) ? existing : existing.holidays ?? existing.items ?? [];
        if (list.length) return "already";
        await karim.post("/holidays", { name: "Christmas", days: ["2026-12-25"] });
        await karim.post("/holidays", { name: "New Year's Day", days: ["2027-01-01"] });
        await karim.post("/holidays", { name: "Armenian Christmas", days: ["2027-01-06"] });
        return "3 added";
    });

    await step("Company: people's own working weeks", async () => {
        if (rows("SELECT id FROM user_schedules LIMIT 1").length) return "already";
        const week = (days, start, end) => days.map((weekday) => ({ weekday, startMinute: start, endMinute: end }));
        // weekday: 0 Sunday … 6 Saturday
        await karim.put("/employees/24/schedule", { followsDefault: false, days: week([1, 2, 3, 4], 8 * 60, 18 * 60) }); // Aoife: four long days
        await karim.put("/employees/20/schedule", { followsDefault: false, days: week([1, 2, 3, 4, 5], 9 * 60, 14 * 60) }); // Marc: mornings, studying
        await karim.put("/employees/22/schedule", { followsDefault: false, days: week([1, 2, 4], 10 * 60, 16 * 60) });     // Joud: three days
        return "3 people";
    });

    await step("Company: time off", async () => {
        if (rows("SELECT id FROM time_off_requests LIMIT 1").length) return "already";
        const ask = async (userId, firstDay, lastDay, reason) => (await as(userId)).post("/me/time-off", { firstDay, lastDay, reason });
        const idOf = (made) => made.id ?? made.request?.id;

        const marc = await ask(20, "2026-12-28", "2026-12-31", "Family trip to Tyre over the holidays");
        await karim.post(`/time-off/${idOf(marc)}/approve`, { isPaid: true, note: "Enjoy, and leave the ANATOMA photos with Lina." });

        const hadi = await ask(17, day(5), day(6), "Moving to a new flat");
        await karim.post(`/time-off/${idOf(hadi)}/approve`, { isPaid: false, note: "Approved as unpaid, as agreed." });

        await ask(18, "2027-01-04", "2027-01-08", "Ski week in the Cedars");

        const omar = await ask(19, "2027-01-11", "2027-01-12", "Wedding in Amman");
        await karim.post(`/time-off/${idOf(omar)}/decline`, { note: "The AQA Riyadh handover is that week: can we move it?" });

        // past leave: asked for a later day, approved, then moved to the day it was really taken
        const sofia = await ask(16, "2027-02-01", "2027-02-02", "Doctor's appointment");
        await karim.post(`/time-off/${idOf(sofia)}/approve`, { isPaid: true });
        await karim.post(`/time-off/${idOf(sofia)}/change`, { firstDay: "2026-11-30", lastDay: "2026-11-30", isPaid: true, reason: "Doctor's appointment" });
        return "5 requests";
    });

    await step("Company: excused hours", async () => {
        if (rows("SELECT id FROM hour_excuses LIMIT 1").length) return "already";
        await karim.post("/employees/17/hour-excuses", { month: "2026-11", kind: "minutes", minutes: 120, isPaid: true, note: "Dentist appointment" });
        await karim.post("/employees/21/hour-excuses", { month: "2026-10", kind: "minutes", minutes: 90, isPaid: false, note: "Left early for a personal matter" });
        await karim.post("/employees/23/hour-excuses", { month: TODAY.slice(0, 7), kind: "minutes", minutes: 60, isPaid: true, note: "At the municipality for the ANATOMA permit" });
        return "3 added";
    });

    await step("Company: salary advances", async () => {
        if (rows("SELECT id FROM salary_advances LIMIT 1").length) return "already";
        // history: one being repaid since October, one paid back early in cash
        sql(`INSERT INTO salary_advances (user_id, amount, asked_amount, currency, status, reason, created_at, created_by_id, decided_at, decided_by_id, decision_note, given_on)
             VALUES (19, 1200, 1200, 'USD', 'approved', 'Car repair after the accident', ${q(at("2026-10-02", 10))}, 19, ${q(at("2026-10-03", 11))}, ${KARIM}, 'Over three months.', '2026-10-05');
             INSERT INTO salary_advance_repayments (advance_id, month, amount) VALUES (LAST_INSERT_ID(), '2026-10-01', 400), (LAST_INSERT_ID(), '2026-11-01', 400), (LAST_INSERT_ID(), '2026-12-01', 400);
             INSERT INTO salary_advances (user_id, amount, asked_amount, currency, status, reason, created_at, created_by_id, decided_at, decided_by_id, given_on, settled_kind, settled_amount, settled_on, settled_by_id, settlement_note)
             VALUES (21, 900, 900, 'USD', 'approved', 'School fees for the new term', ${q(at("2026-09-08", 9))}, 21, ${q(at("2026-09-08", 15))}, ${KARIM}, '2026-09-10', 'cash', 450, '2026-10-20', ${KARIM}, 'Paid back the rest in cash.');
             INSERT INTO salary_advance_repayments (advance_id, month, amount) VALUES (LAST_INSERT_ID(), '2026-09-01', 450), (LAST_INSERT_ID(), '2026-10-01', 450);`);
        // this month: one recorded by Karim, one asked and waiting
        await karim.post("/company/salary-advances", {
            userId: 22, amount: 600, givenOn: day(-2), note: "Laptop repair",
            months: [{ month: "2027-01-01", amount: 300 }, { month: "2027-02-01", amount: 300 }],
        });
        await (await as(20)).post("/me/salary-advances", { amount: 500, reason: "Deposit for a new flat" });
        return "4 advances";
    });

    await step("Company: project cost budgets", async () => {
        if (rows("SELECT id FROM project_budgets LIMIT 1").length) return "already";
        // [project, departments, revenue share for labour by department, expenses]
        const plans = [
            [2, { 12: 52000, 13: 21000, 14: 9000 }, 6000, [["2026-09-01", "Budget at schematic design"], ["2026-11-15", "Pool pavilion added by the client"]]],
            [3, { 12: 88000, 13: 34000, 14: 14000, 15: 6000 }, 9000, [["2026-09-15", "Budget agreed with the partners"]]],
            [6, { 12: 150000, 13: 52000, 14: 26000, 15: 12000 }, 18000, [["2026-09-01", "First budget for the hotel wing"], ["2026-12-01", "Canopy redesign after the structural review"]]],
            [8, { 12: 41000, 13: 17000, 14: 8000 }, 5000, [["2026-10-01", "Budget for the remaining stages"]]],
            [9, { 12: 70000, 13: 30000, 14: 11000, 15: 5000 }, 7000, [["2026-10-01", "Budget at concept approval"]]],
            [16, { 12: 95000, 14: 22000 }, 12000, [["2026-10-15", "Budget for concept and schematic design"]]],
        ];
        let versions = 0;
        for (const [project, departments, expenses, history] of plans) {
            for (const [i, [effectiveFrom, reason]] of history.entries()) {
                const grow = 1 + i * 0.12;
                await karim.put(`/projects/${project}/budget`, {
                    reason, effectiveFrom,
                    lines: [
                        ...Object.entries(departments).map(([teamId, amount]) => ({ teamId: Number(teamId), category: null, amount: Math.round(amount * grow) })),
                        { teamId: null, category: "expenses", amount: Math.round(expenses * grow) },
                    ],
                });
                versions++;
            }
        }
        return `${versions} versions on ${plans.length} projects`;
    });

    await step("Company: a reopened month", async () => {
        if (rows("SELECT month FROM reopened_months LIMIT 1").length) return "already";
        await karim.put("/reopened-months/2026-11", { openUntil: day(7), note: "Late hours from the Gem Lake Park site trip" });
        return "November";
    });

    await step("Company: next year's cash book opening", async () => {
        if (rows("SELECT year FROM company_cash_openings LIMIT 1").length) return "already";
        await karim.put("/company/cash/2027/opening", { amount: 186500, reason: "Bank balances on 31 Dec 2026, from the year-end statement" });
        return "2027";
    });
}
