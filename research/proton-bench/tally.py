"""python tally.py <round>: once the readers are done, joins their scores with the key and prints each arm's share of usable
answers, its mean score, time and cost, and the same per kind of question ("kind" in the plan, or the id's first word).
Readers' files are blind/<round>-grades*.json: {code: {accuracy, completeness, depth, grounding, clarity, scope, wrong}}.
What was settled between them goes in blind/<round>-settled.json: {code: accuracy}. The rest is their mean."""
import collections
import glob
import json
import os
import statistics
import sys

sys.stdout.reconfigure(encoding="utf-8")
name = sys.argv[1]
SCORES = ["accuracy", "completeness", "depth", "grounding", "clarity", "scope"]


def read(path):
    return json.load(open(path, encoding="utf-8"))


key = read(f"blind/{name}-key.json")
settled = read(f"blind/{name}-settled.json") if os.path.exists(f"blind/{name}-settled.json") else {}
kinds = {q["id"]: q.get("kind", q["id"].split("_")[0]) for q in read(os.environ.get("BENCH_PLAN", "plan.json"))}
given = collections.defaultdict(list)
for path in sorted(glob.glob(f"blind/{name}-grades*.json")):
    for code, scores in read(path).items():
        given[code].append(scores)
missing = set(key) - set(given)
if missing:
    sys.exit(f"Not graded yet: {sorted(missing)}")

rows = []
for code, (label, run) in key.items():
    score = {s: statistics.mean(g[s] for g in given[code]) for s in SCORES}
    score["accuracy"] = settled.get(code, score["accuracy"])
    usable = score["accuracy"] >= 2 and min(score["completeness"], score["grounding"], score["scope"]) >= 1
    rows.append({"code": code, "label": label, "run": run, "kind": kinds[run.rsplit("-", 1)[0]], "usable": usable, "total": sum(score.values()), **score})
json.dump(rows, open(f"blind/{name}-scored.json", "w", encoding="utf-8"), indent=1)

labels = list(dict.fromkeys(r["label"] for r in rows))
for label in labels:
    mine = [r for r in rows if r["label"] == label]
    turns = [t for t in read(f"runs/{label}.json") if t["run"] in {r["run"] for r in mine}]
    usable, cost = sum(r["usable"] for r in mine), sum(t["cost"] for t in turns)
    print(f"{label}: {usable} of {len(mine)} usable ({usable / len(mine):.0%}), wrong {sum(r['accuracy'] < 1 for r in mine)}, "
          f"score {statistics.mean(r['total'] for r in mine):.1f} of 12, median {statistics.median(t['seconds'] for t in turns):.1f}s, "
          f"slowest {max(t['seconds'] for t in turns):.0f}s, ${cost:.2f}, ${cost / max(usable, 1):.4f} a usable answer")
print()
for kind in dict.fromkeys(kinds.values()):
    cells = [(label, [r["usable"] for r in rows if r["label"] == label and r["kind"] == kind]) for label in labels]
    print(f"{kind:<12}" + "  ".join(f"{label} {sum(u)}/{len(u)}" for label, u in cells if u))
