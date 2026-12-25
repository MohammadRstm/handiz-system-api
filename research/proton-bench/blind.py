"""python blind.py <round> <sheets> <label=run,run...> ...: mixes the arms' answers, question by question, into
blind/<round>-sheet<n>.md, so a reader can't tell which arm wrote what. The key is blind/<round>-key.json: open it only
once every score is in. The plan (plan.json, or BENCH_PLAN) may give each question its key facts in "facts"."""
import collections
import json
import os
import random
import sys

name, sheets, *arms = sys.argv[1:]
sheets = [[] for _ in range(int(sheets))]
random.seed(f"proton-bench-{name}")
plan = json.load(open(os.environ.get("BENCH_PLAN", "plan.json"), encoding="utf-8"))

answers = collections.defaultdict(list)
for arm in arms:
    label, runs = arm.split("=")
    chats = collections.defaultdict(list)
    for row in json.load(open(f"runs/{label}.json", encoding="utf-8")):
        chats[row["run"]].append(row)
    for run, rows in chats.items():
        if run.rsplit("-", 1)[1] in runs.split(","):
            answers[rows[0]["id"]].append((label, run, rows))

key = {}
for i, question in enumerate(plan):
    found = answers[question["id"]]
    random.shuffle(found)
    page = [f"# Question {question['id']}\nAsked: {' / '.join(question['turns'])}\nKey facts: {question.get('facts', '')}\n"]
    for label, run, rows in found:
        code = f"{name}{len(key) + 1:03}"
        key[code] = [label, run]
        reply = rows[0]["reply"] if len(rows) == 1 else "\n\n".join(f"[turn {r['turn']}] {r['reply']}" for r in rows)
        page.append(f"## {code}\n{reply or '(no answer)'}\n")
    sheets[i % len(sheets)].append("\n".join(page))

os.makedirs("blind", exist_ok=True)
for i, pages in enumerate(sheets):
    open(f"blind/{name}-sheet{i + 1}.md", "w", encoding="utf-8").write("\n\n".join(pages))
json.dump(key, open(f"blind/{name}-key.json", "w", encoding="utf-8"))
print(len(key), "answers in", len(sheets), "sheets")
