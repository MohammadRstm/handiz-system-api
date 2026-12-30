// Checks the demo's pages have something to show: each page's own API call, as someone who opens it, with how much
// came back. Read-only.  node deploy/demo-seed/verify.mjs
import { as, day, TODAY } from "./lib.mjs";

const month = TODAY.slice(0, 7);
// [who, label, path]
const CHECKS = [
    [1, "Company overview", `/company/overview?from=${month}-01&to=${TODAY}`],
    [1, "Forecast tab", "/finance/insights/company/forecast?months=3"],
    [1, "Pipeline tab", "/finance/insights/company/pipeline"],
    [1, "Workload", "/reports/workload/design"],
    [1, "Not logging", "/reports/not-logging"],
    [1, "Expenses: overhead", "/company/overhead"],
    [1, "Expenses: one-offs", `/company/overhead/one-offs?month=${month}`],
    [1, "Calendar: holidays", `/holidays?year=${TODAY.slice(0, 4)}`],
    [1, "Calendar", `/company/calendar?year=${TODAY.slice(0, 4)}`],
    [1, "Schedules", "/company/schedules"],
    [1, "Time off", "/time-off"],
    [1, "Salary advances", "/company/salary-advances"],
    [1, "Meetings", `/meetings?from=${day(-30)}&to=${day(14)}`],
    [1, "Messages", "/messages/conversations"],
    [12, "Messages (Lina)", "/messages/conversations"],
    [1, "Notifications", "/notifications"],
    [12, "Notifications (Lina)", "/notifications"],
    [1, "Talent: jobs", "/talent/jobs"],
    [1, "Talent: applicants", "/talent/applications"],
    [1, "Lead Search: searches", "/lead-search/searches"],
    [1, "Lead Search: opportunities", "/opportunities?show=all"],
    [1, "Social: ads", "/social/ads"],
    [1, "Social: leads", "/social/leads"],
    [25, "Social: enquiries", "/social/enquiries"],
    [25, "Social: prompts", "/social/prompts"],
    [25, "Social: what Higgsfield made", "/social/generations"],
    [1, "Higgsfield spending", "/social/generations/budget"],
    [1, "Proton: follow-ups", "/proton/follow-ups"],
    [1, "Proton: what I changed", "/proton/changes?days=30"],
    [1, "Proton: chats", "/proton/conversations"],
    [1, "Proton: memory file", "/proton/memory-file"],
    [1, "Proton: company facts", "/proton/company-facts"],
    [12, "Handed out (Lina)", "/me/handed-out?days=14"],
    [12, "Proton: chats (Lina)", "/proton/conversations"],
];

/** How much an answer holds: an array's length, or each array inside an object. */
function size(value) {
    if (Array.isArray(value)) return `${value.length} items`;
    if (value && typeof value === "object") {
        const parts = Object.entries(value).filter(([, v]) => Array.isArray(v)).map(([k, v]) => `${k} ${v.length}`);
        return parts.length ? parts.slice(0, 5).join(", ") : Object.keys(value).slice(0, 6).join(", ");
    }
    return String(value);
}

for (const [who, label, path] of CHECKS) {
    const me = await as(who);
    const res = await me.raw("GET", path);
    let detail = "";
    if (res.ok) detail = size(await res.json().catch(() => null));
    else detail = (await res.text()).slice(0, 140);
    console.log(`${res.ok ? "ok  " : "FAIL"} ${res.status} ${label.padEnd(30)} ${detail}`);
}
