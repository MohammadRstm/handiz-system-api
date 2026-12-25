"""python collect.py <label>: joins the answers in runs/<label>/ with what the API recorded about them (proton_usage),
writes runs/<label>.json and prints one line per question and a total. See README.md for the BENCH_... variables."""
import glob
import json
import os
import statistics
import subprocess
import sys

sys.stdout.reconfigure(encoding="utf-8")
label = sys.argv[1]
database = os.environ.get("BENCH_DB_PREFIX", "handiz_bench_") + label
QUERY = """select id, conversation_id, outcome, round_trips, input_tokens, cache_read_tokens, cache_write_tokens,
output_tokens, cost_usd, tools, json_extract(diagnostics, '$.budget.stage') stage,
if(json_extract(diagnostics, '$.analysis.started'), json_unquote(json_extract(diagnostics, '$.analysis.reason')), '') analysis
from proton_usage order by id"""


def usage_by_conversation():
    mysql = ["docker", "exec", "-i", "-e", "MYSQL_PWD", os.environ["BENCH_MYSQL_CONTAINER"],
             "mysql", "-u" + os.environ["BENCH_MYSQL_USER"], "--default-character-set=utf8mb4", "--batch", "--raw", database]
    env = {**os.environ, "MYSQL_PWD": os.environ["BENCH_MYSQL_PASSWORD"]}
    out = subprocess.run(mysql, input=QUERY, capture_output=True, text=True, encoding="utf-8", env=env, check=True).stdout
    lines = out.rstrip("\n").split("\n")
    names, found = lines[0].split("\t"), {}
    for line in lines[1:]:
        row = dict(zip(names, line.split("\t")))
        found.setdefault(row["conversation_id"], []).append(row)
    return found


def main():
    usage, rows = usage_by_conversation(), []
    for path in sorted(glob.glob(f"runs/{label}/*.json")):
        trace = json.load(open(path, encoding="utf-8"))
        chat = next((t["response"]["conversationId"] for t in trace["turns"] if t.get("response")), None)
        recorded = usage.get(chat, [])
        for i, turn in enumerate(trace["turns"]):
            u = recorded[i] if i < len(recorded) else None
            tools = json.loads(u["tools"] or "[]") if u else []
            rows.append({
                "id": trace["id"], "run": trace["run"], "turn": i + 1, "question": turn["question"],
                "reply": (turn.get("response") or {}).get("reply", ""), "seconds": round(turn["seconds"], 1),
                "outcome": u["outcome"] if u else "error", "stage": u["stage"] if u else None,
                "analysis": u["analysis"] if u else "",
                "calls": len(tools), "failed_calls": sum(t["status"].lower() != "ok" for t in tools),
                "model_calls": int(u["round_trips"]) if u else 0,
                "input": sum(int(u[c]) for c in ("input_tokens", "cache_read_tokens", "cache_write_tokens")) if u else 0,
                "output": int(u["output_tokens"]) if u else 0, "cost": float(u["cost_usd"]) if u else 0.0,
                "error": turn.get("error") or turn.get("body"),
            })

    json.dump(rows, open(f"runs/{label}.json", "w", encoding="utf-8"), indent=1, ensure_ascii=False)
    for r in rows:
        print(f"{r['run']:<14} {r['turn']} {r['outcome']:<9} calls {r['calls']:>2} ({r['failed_calls']} failed) model calls {r['model_calls']:>2} "
              f"{r['seconds']:>5}s out {r['output']:>5} ${r['cost']:.4f} {r['analysis']}")
    if rows:
        print(f"\n{label}: {len(rows)} answers, {sum(r['outcome'] != 'answered' for r in rows)} not finished, "
              f"median {statistics.median(r['seconds'] for r in rows):.1f}s, slowest {max(r['seconds'] for r in rows)}s, "
              f"${sum(r['cost'] for r in rows):.3f}")


main()
