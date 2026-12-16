// Proton's chats: real questions asked as Karim and Lina once everything else is in, so their chat lists show real
// answers (with charts and sources), and so Proton itself keeps a follow-up, remembers a note, and makes changes the
// person confirms (which then show under "What I changed", with undo). Each question costs a few cents of the demo's
// own Anthropic key.
import { as, q, rows, step } from "./lib.mjs";

const KARIM = 1, LINA = 12;

// [person, questions in one chat (each a string, or [string, confirm the card it proposes?])]
const CHATS = [
    [KARIM, ["What needs my attention today?", "Which of those overdue invoices should I chase first, and who is the contact?"]],
    [KARIM, ["Forecast the company's cash for the next three months. What should I worry about?"]],
    [KARIM, ["Walk me through the pipeline: what should I chase this week?"]],
    [KARIM, ["Who on the design team is overloaded, and who has room to take on the Jeddah waterfront pavilions tender?"]],
    [KARIM, ["Remind me on Friday at 10 to call Al Hamdan Holdings about the HHPM Villa invoice, and note that I'm waiting on the signed variation from the Saade family."]],
    [KARIM, [["Set ANATOMA's progress to 35%.", true]]],
    [KARIM, ["Remember that on Mondays I want the cash forecast before anything else."]],
    [KARIM, ["What is the outlook for construction costs in Saudi Arabia next year, and what does it mean for our Riyadh projects?"]],
    [LINA, ["Where are we on Gem Lake Park?"]],
    [LINA, ["What did I hand out, and what's late?"]],
    [LINA, [["Ask Joud to draft the Ripple lighting fixture schedule by next Wednesday.", true]]],
    [LINA, ["How do the team's hours this month compare with November, person by person?"]],
];

export async function seedChats() {
    for (const [person, questions] of CHATS) {
        const first = Array.isArray(questions[0]) ? questions[0][0] : questions[0];
        await step(`Proton chat (${person === KARIM ? "Karim" : "Lina"}): ${first.slice(0, 60)}`, async () => {
            if (rows(`SELECT m.id FROM proton_conversation_messages m JOIN proton_conversations c ON c.id=m.conversation_id
                      WHERE c.user_id=${person} AND m.role='user' AND m.text=${q(first)} LIMIT 1`).length) return "already";
            const me = await as(person);
            let conversationId = null, confirmed = 0;
            for (const item of questions) {
                const [text, confirm] = Array.isArray(item) ? item : [item, false];
                const reply = await me.post("/proton/messages", { conversationId, text });
                conversationId = reply.conversationId;
                const cards = [...(reply.pendingActions ?? []), ...(reply.pendingAction ? [reply.pendingAction] : [])];
                if (confirm) {
                    for (const card of cards) {
                        try {
                            await me.post(`/proton/actions/${card.id}/confirm`, { conversationId });
                        } catch (error) {
                            // an everyday change Proton carried out at once has no card left to confirm
                            if (!String(error.message).includes("proton_action_not_pending")) throw error;
                        }
                        confirmed++;
                    }
                }
            }
            return `answered${confirmed ? `, ${confirmed} change confirmed` : ""}`;
        });
    }
}
