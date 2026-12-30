// Fills the Handiz demo with data for every page, so Proton and the rest can be shown with something to work on.
//
//   node deploy/demo-seed/seed-demo.mjs              everything, in order
//   node deploy/demo-seed/seed-demo.mjs hours proton just those parts
//
// It works on the live demo (https://system.handiz.org) through its API as the lead's own people, so the app's rules
// hold, and with SQL on the demo's database for history and figures no endpoint makes. Each step checks first and
// skips what is already there, so running it again is safe. Back up the database first, and afterwards run
// `./demo-reset.sh save` on the server so the nightly reset keeps the new data (docs/demo.md, "Demo data").
import { seedHours } from "./hours.mjs";
import { seedCompany } from "./company.mjs";
import { seedProton } from "./proton.mjs";
import { seedSocial } from "./social.mjs";
import { seedTeamwork } from "./teamwork.mjs";
import { seedTalent } from "./talent.mjs";
import { seedLeads } from "./leads.mjs";
import { seedOpportunities } from "./opportunities.mjs";
import { seedChats } from "./chats.mjs";

const PARTS = {
    hours: seedHours,
    company: seedCompany,
    proton: seedProton,
    social: seedSocial,
    teamwork: seedTeamwork,
    talent: seedTalent,
    leads: seedLeads,
    opportunities: seedOpportunities,
    // last: Proton is asked real questions about everything above
    chats: seedChats,
};

const chosen = process.argv.slice(2);
for (const name of chosen.length ? chosen : Object.keys(PARTS)) {
    if (!PARTS[name]) throw new Error(`No part named ${name}. Parts: ${Object.keys(PARTS).join(", ")}`);
    console.log(`\n# ${name}`);
    await PARTS[name]();
}
