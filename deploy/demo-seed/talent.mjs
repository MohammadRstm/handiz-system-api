// Talent: job openings (made and opened through the API) and the people who applied, through the website's own
// careers form with a one-page PDF CV each (so their CVs open), then moved along the stages, with notes and dates
// spread over the last weeks.
import { api, as, at, day, q, rows, sql, step } from "./lib.mjs";

const KARIM = 1;

/** A one-page PDF with a few lines of text, enough to stand in for a CV. */
function cvPdf(lines) {
    const text = lines.map((l, i) => `BT /F1 ${i ? 11 : 18} Tf 60 ${780 - i * 22} Td (${l.replace(/[()\\]/g, "")}) Tj ET`).join("\n");
    const objects = [
        "<</Type/Catalog/Pages 2 0 R>>",
        "<</Type/Pages/Kids[3 0 R]/Count 1>>",
        "<</Type/Page/Parent 2 0 R/MediaBox[0 0 595 842]/Contents 4 0 R/Resources<</Font<</F1 5 0 R>>>>>>",
        `<</Length ${text.length}>>stream\n${text}\nendstream`,
        "<</Type/Font/Subtype/Type1/BaseFont/Helvetica>>",
    ];
    let pdf = "%PDF-1.4\n";
    const offsets = [];
    objects.forEach((o, i) => { offsets.push(pdf.length); pdf += `${i + 1} 0 obj${o}endobj\n`; });
    const xref = pdf.length;
    pdf += `xref\n0 ${objects.length + 1}\n0000000000 65535 f \n${offsets.map((o) => `${String(o).padStart(10, "0")} 00000 n \n`).join("")}`;
    pdf += `trailer<</Size ${objects.length + 1}/Root 1 0 R>>\nstartxref\n${xref}\n%%EOF`;
    return Buffer.from(pdf, "latin1");
}

const JOBS = [
    {
        key: "viz", title: "3D Visualiser", city: "Beirut", country: "LB", workplace: "hybrid", contractType: "full_time",
        description: "We are looking for a 3D visualiser to join our visualisation team and turn our projects into images and films that win clients: villas, hotels and public spaces across Lebanon and the Gulf. You will work closely with the architects from concept to marketing.",
        payMin: 1800, payMax: 2600, payCurrency: "USD", payShown: true, portfolio: "required", closesIn: 30,
        requirements: [["Three years of architectural visualisation", true], ["Strong in 3ds Max or Blender, with Corona or V-Ray", true], ["Experience with Unreal Engine or real-time rendering", false]],
    },
    {
        key: "pa", title: "Project Architect", city: "Riyadh", country: "SA", workplace: "on_site", contractType: "full_time",
        description: "A project architect to lead our hospitality and residential projects in Riyadh from schematic design to construction, working with our Beirut studio and the clients on site.",
        payMin: null, payMax: null, payCurrency: null, payShown: false, portfolio: "required", closesIn: 45,
        requirements: [["Six years of practice, with projects taken to construction", true], ["Led a project through construction documents", true], ["Hospitality projects", false], ["Works in Arabic and English", false]],
    },
    {
        key: "intern", title: "Interior Design Intern", city: "Beirut", country: "LB", workplace: "on_site", contractType: "internship",
        description: "A three-month internship in our interior design team, working on real projects: material boards, furniture schedules and drawings, with a senior designer as your mentor.",
        payMin: 500, payMax: 500, payCurrency: "USD", payShown: true, portfolio: "optional", closesIn: 20,
        requirements: [["Studying interior design or architecture", true], ["SketchUp and AutoCAD", false]],
    },
    {
        key: "junior", title: "Junior Architect", city: "Beirut", country: "LB", workplace: "on_site", contractType: "full_time",
        description: "A junior architect for our architecture team, working on drawings and models for villas and public projects under a senior architect.",
        payMin: 1300, payMax: 1700, payCurrency: "USD", payShown: true, portfolio: "required", closesIn: 10, close: true,
        requirements: [["A degree in architecture", true], ["Revit or ArchiCAD", true]],
    },
];

// [name, email, city, country, job key (null: the general pool), right to work, days ago, status, note]
const PEOPLE = [
    ["Maya Tannous", "maya.tannous@example.com", "Beirut", "LB", "viz", "yes", 14, "interview", "Strong night renders; interview with Lina and Aoife on Thursday."],
    ["Georges Akl", "georges.akl@example.com", "Jounieh", "LB", "viz", "yes", 11, "shortlisted", "Good Unreal work, check the stills."],
    ["Sana Itani", "sana.itani@example.com", "Beirut", "LB", "viz", "yes", 9, "new", null],
    ["Daniel Moreau", "daniel.moreau@example.com", "Lyon", "FR", "viz", "needs_visa", 6, "not_selected", "Lovely work but wants to stay remote full time."],
    ["Ali Rahal", "ali.rahal@example.com", "Riyadh", "SA", "pa", "yes", 19, "offer", "Offer sent: start in February, to lead the HHPM Villa construction phase."],
    ["Noor Al Fayez", "noor.alfayez@example.com", "Amman", "JO", "pa", "needs_visa", 12, "interview", "Hospitality background, two hotels in Aqaba."],
    ["Khaled Mansour", "khaled.mansour@example.com", "Jeddah", "SA", "pa", "yes", 4, "new", null],
    ["Yara Chamoun", "yara.chamoun@example.com", "Beirut", "LB", "intern", "yes", 8, "shortlisted", "ALBA, 4th year. Nice material boards."],
    ["Ralph Gemayel", "ralph.gemayel@example.com", "Byblos", "LB", "intern", "yes", 5, "new", null],
    ["Lynn Saab", "lynn.saab@example.com", "Beirut", "LB", "junior", "yes", 40, "hired", "Started on 1 December in the Architecture team."],
    ["Tony Haddad", "tony.haddad@example.com", "Zahle", "LB", "junior", "yes", 38, "not_selected", null],
    ["Rasha Daher", "rasha.daher@example.com", "Tripoli", "LB", null, null, 16, "new", "Landscape architect, keep in mind for the Gulf projects."],
    ["Elie Nassar", "elie.nassar@example.com", "Beirut", "LB", null, null, 3, "new", null],
];

export async function seedTalent() {
    const karim = await as(KARIM);

    await step("Talent: job openings", async () => {
        if (rows("SELECT id FROM job_positions LIMIT 1").length) return "already";
        for (const job of JOBS) {
            const { key, closesIn, close, requirements, ...body } = job;
            const made = await karim.post("/talent/jobs", {
                ...body, ownerId: KARIM, closesOn: day(closesIn),
                requirements: requirements.map(([text, mustHave]) => ({ text, mustHave })),
            });
            const id = made.id ?? rows(`SELECT id FROM job_positions WHERE title=${q(job.title)}`)[0].id;
            await karim.post(`/talent/jobs/${id}/open`);
            const opened = key === "junior" ? 50 : key === "pa" ? 25 : 18;
            sql(`UPDATE job_positions SET created_at=${q(at(day(-opened - 2), 10))}, opened_at=${q(at(day(-opened), 10))} WHERE id=${id};`);
        }
        return `${JOBS.length} jobs`;
    });

    await step("Talent: people who applied", async () => {
        if (rows("SELECT id FROM applicants LIMIT 1").length) return "already";
        const slugs = Object.fromEntries(JOBS.map((j) => [j.key, rows(`SELECT slug FROM job_positions WHERE title=${q(j.title)}`)[0]?.slug]));
        for (const [name, email, city, country, job, rightToWork, ago, , ] of PEOPLE) {
            const form = new FormData();
            for (const [k, v] of Object.entries({
                name, email, phone: "+961 70 000 000", city, country, consent: "true", privacyNoticeVersion: "2026-11",
                heardFrom: ago % 2 ? "Instagram" : "LinkedIn", keepForFuture: job ? "false" : "true", website: "",
                ...(job ? { job: slugs[job], rightToWork } : {}),
                ...(job && job !== "intern" ? { portfolioUrl: `https://www.behance.net/${email.split("@")[0].replace(".", "")}` } : {}),
            })) form.append(k, v);
            form.append("cv", new Blob([cvPdf([name, `${city}, ${country}`, email, "", "Experience", "Architecture and design studios, 2019 to today", "Education", "Bachelor of Architecture"])], { type: "application/pdf" }), `${name.replace(/ /g, "-")}-CV.pdf`);
            await api("POST", "/public/website/careers/applications", { body: form });
        }
        // then where each one stands, and when they applied
        for (const [, email, , , job, , ago, status, note] of PEOPLE) {
            const app = rows(`SELECT a.id FROM job_applications a JOIN applicants p ON p.id=a.applicant_id WHERE p.email=${q(email)} ORDER BY a.id DESC LIMIT 1`)[0];
            if (!app) continue;
            if (status !== "new") {
                // the stages in order, as people really move
                const path = { shortlisted: ["shortlisted"], interview: ["shortlisted", "interview"], offer: ["shortlisted", "interview", "offer"], hired: ["shortlisted", "interview", "offer", "hired"], not_selected: ["not_selected"] }[status];
                if (job === "junior" && status === "hired") { /* moved before the job closes below */ }
                for (const s of path) await karim.put(`/talent/applications/${app.id}/status`, { status: s, tellApplicant: false });
            }
            if (note) await karim.put(`/talent/applications/${app.id}/note`, { note });
            sql(`UPDATE job_applications SET submitted_at=${q(at(day(-ago), 10 + (ago % 8)))}, status_changed_at=${status === "new" ? q(at(day(-ago), 10 + (ago % 8))) : q(at(day(-Math.max(0, ago - 3)), 15))} WHERE id=${app.id};
                 UPDATE applicants a JOIN job_applications j ON j.applicant_id=a.id SET a.created_at=${q(at(day(-ago), 10))} WHERE j.id=${app.id};`);
        }
        // the junior role was filled: close it
        const junior = rows(`SELECT id FROM job_positions WHERE title='Junior Architect'`)[0];
        if (junior) {
            await karim.post(`/talent/jobs/${junior.id}/close`);
            sql(`UPDATE job_positions SET closed_at=${q(at(day(-20), 12))} WHERE id=${junior.id};`);
        }
        return `${PEOPLE.length} people`;
    });
}
