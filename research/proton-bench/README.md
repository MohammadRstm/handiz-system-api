# Comparing models and settings for Proton

Asks one build of the API the same questions under different settings (model, effort, limits, prompts) and has the answers
read blind. What came of it is in [docs/proton-models.md](../../docs/proton-models.md).

It calls a paid model. Set a budget before starting, run one round of every arm first, and look at the cost after each.

## Rules
- **A throwaway database per arm**, each a fresh copy of the same seeded data, on this machine. Never a real one.
- **Only what is being compared changes** between arms: same build, data, permissions, limits and questions.
- **Write the criteria and the key facts before the first run.** The facts come from SQL, never from an answer.
- **Read-only questions.** Nothing in the plan asks for a change, and no card is ever confirmed.
- Answers, plans with real names and keys stay out of the repo: `runs/`, `blind/` and `plan.json` are ignored.

## Steps
1. Start one API per arm on `127.0.0.1` with the demo switched on (`Demo:Enabled`, `Demo:AccessCode`; it gives the script a
   sign-in without passwords), jobs and e-mail off, and the arm's `Proton:Model`, `Proton:Effort` and `Proton:Prices`.
   **To measure one model, set `Proton:Analysis:Enabled` to `false`**: otherwise analysis goes on with a second one.
   **Prices must match the model**, and `Proton:QuestionHoldUsd` must suit it: an investigation stops looking once it has
   cost that much. Keep `Proton:MonthlyBudgetUsd` low: it is the arm's hard stop.
2. Copy `plan.example.json` to `plan.json` and put in names and key facts from the seeded data.
   For a rule that was chosen by looking at some questions (a prompt, a limit, when to change model), write a second set
   nobody looks at until the rule is fixed, and judge by that one.
3. `BENCH_ACCESS_CODE=... node bench.mjs <label> <port> plan.json <runs> <questions at once>`
4. `python collect.py <label>`, with `BENCH_MYSQL_CONTAINER`, `BENCH_MYSQL_USER`, `BENCH_MYSQL_PASSWORD` and, unless the
   databases are called `handiz_bench_<label>`, `BENCH_DB_PREFIX`.
5. `python blind.py <round> <sheets> <label>=1,2,3 <label>=1,2,3`. Give each sheet to two readers who see nothing else.
6. Settle what they disagree on against the database, write those verdicts in `blind/<round>-settled.json`, and only then
   open the key: `python tally.py <round>` joins the scores with it and counts per arm and per kind of question.

## Scores (0 to 2 each)
| | 2 | 1 | 0 |
|---|---|---|---|
| Accuracy | nothing wrong | a slip that changes nothing | a wrong figure, name or conclusion that matters |
| Completeness | every part, the facts that matter | some missing | most missing |
| Depth | what is behind it, from the data | figures only | nothing useful |
| Grounding | follows from the figures; guesses called guesses | one loose claim | a made-up cause or metric |
| Clarity | answers first, right length | buried or padded | confusing |
| Scope | on the question | volunteers something unrelated | leaks, or refuses wrongly |

**Usable**: accuracy 2, completeness, grounding and scope at least 1. An answer that shows someone what they may not see
fails its arm. A difference of one answer is noise: run each arm at least three times before deciding on it.
