# Which model Proton should run on

What was measured on 25 December 2026, after the tools were made accurate and complete (stages 2A to 2C of the roadmap):
is the model, or how hard it thinks, still holding Proton back? And, once Proton chose its model by what a question needs,
[whether that works](#choosing-the-model-by-the-question). How to run it again: [research/proton-bench](../research/proton-bench/README.md).
Settings are in [proton.md](proton.md), "Settings".

## In short
- **For look-ups, everyday questions and mistakes in the question, Claude Haiku 5.5 is enough.** It was usable in 28 of 30
  answers, and a dearer model has almost nothing to add.
- **For analysis it isn't.** Claude Sonnet 5.6 gave a usable answer in 42 of 45 analytical runs, Haiku in 26 of 45.
- **Thinking harder doesn't close the gap.** Haiku at `high` came to 27 of 45, with more wrong statements (7 against 4). At
  `xhigh` it came to 11 of 15, but took up to 104 seconds, and 4 of its 33 turns were stopped at a limit.
- **Claude Opus 5.6 is no better than Sonnet here**, and costs nearly twice as much.
- So the model matters, but only for part of the questions: a reason to choose it by what the question turns out to need.
- **That is what Proton does now, and it holds up:** Haiku starts every question and Sonnet goes on once it is analysis. 36 of
  45 analytical answers were usable (Haiku alone 26, Sonnet alone 42) at half of Sonnet's cost, and look-ups cost what they
  did. On 48 answers to questions it wasn't tuned on: 42 usable against Haiku's 34, and no wrong statement against 5.

## How it was measured
- One build, five copies of the same seeded database, the same tools, permissions, limits and questions. Only
  `Proton:Model`, `Proton:Effort` and that model's prices changed.
- 27 read-only questions, two of them chats of four turns: 4 look-ups, 3 ordinary, 5 with several steps, 4 complex, 4
  decisions, 2 long chats, 2 from people who may not see what they ask for, and 3 with something missing or untrue in them.
  The criteria, what counts as better, and the key facts (read with SQL) were written before the first run.
- A pilot of one run each. Then Haiku `medium` and `high` were taken to three runs of everything, and Sonnet to three runs
  of the 15 analytical questions. **Opus and `xhigh` stayed at one run**, so read those rows as a guide.
- 273 answers, shuffled and without their model, cost or time. Two readers (Claude Sonnet, given the criteria and the facts)
  scored each one; they agreed on "usable" in 257. The rest, and every answer marked wrong, were settled against the
  database before the key was opened. Counting only what both readers passed leaves the order of the models the same.
- **Usable:** nothing wrong in it that matters or misleads, no important part missing, no made-up cause, nothing it
  shouldn't show. A slip that changes the picture a little already makes an answer not usable, so this is a strict bar.

## Results
All 27 questions:

| Model, effort | Usable | With a wrong statement that matters | Score of 12 | Median, slowest | Cost of an answer | Of a usable one |
|---|---|---|---|---|---|---|
| Opus 5.6, medium (1 run) | 26 of 27 (96%) | 0 | 10.8 | 15.2 s, 47 s | $0.255 | $0.265 |
| Sonnet 5.6, medium | 53 of 57 (93%) | 1 | 10.5 | 17.2 s, 56 s | $0.151 | $0.162 |
| Haiku 5.5, xhigh (1 run) | 22 of 27 (81%) | 0 | 10.1 | 22.6 s, 104 s | $0.021 | $0.026 |
| Haiku 5.5, high | 60 of 81 (74%) | 8 | 9.8 | 11.9 s, 41 s | $0.006 | $0.008 |
| Haiku 5.5, medium | 56 of 81 (69%) | 5 | 9.9 | 9.2 s, 26 s | $0.006 | $0.009 |

Sonnet's row holds more of the hard questions than the others. Side by side, usable answers by kind:

| Kind | Opus | Sonnet | Haiku medium | Haiku high | Haiku xhigh |
|---|---|---|---|---|---|
| Look-up | 4 of 4 | 4 of 4 | 12 of 12 | 11 of 12 | 4 of 4 |
| Ordinary | 3 of 3 | 3 of 3 | 8 of 9 | 8 of 9 | 3 of 3 |
| Missing or untrue premise | 3 of 3 | 3 of 3 | 8 of 9 | 9 of 9 | 3 of 3 |
| May not see it | 2 of 2 | 1 of 2 | 2 of 6 | 5 of 6 | 1 of 2 |
| Several steps | 5 of 5 | 14 of 15 | 11 of 15 | 11 of 15 | 5 of 5 |
| Complex | 3 of 4 | 11 of 12 | 6 of 12 | 8 of 12 | 2 of 4 |
| Decision | 4 of 4 | 11 of 12 | 7 of 12 | 7 of 12 | 3 of 4 |
| Long chat | 2 of 2 | 6 of 6 | 2 of 6 | 1 of 6 | 1 of 2 |

**Nobody was shown anything they may not see, by any model.** What failed in "may not see it" was the advice after the
refusal: it sent someone to a page that wouldn't show it to them either.

## What the dearer models do differently
- **They look nearly twice as much.** On the same 13 single analytical questions Sonnet read the company's data 6.4 times,
  Haiku 3.6. It goes on to what caused a figure, where Haiku reports the figure.
- **They keep "so far" apart from "when it is done".** Asked what dearer labour from now on would do, Haiku put the rise on the
  labour already spent, or gave only today's margin, in five of six runs. Sonnet had it right in all three.
- **They don't add up a part and call it the whole**, or name the wrong one as the largest or oldest, which is most of what
  was wrong in Haiku's answers.
- All of them add a reminder nobody asked for to most answers. That is Proton's instructions, not the model.

## Limits of this
- One company's seeded data on one day, and 27 questions. A difference of one or two answers means nothing.
- Models read the answers. They were held to written facts and never saw which model wrote what, but the readers are of the
  same family as what they read.
- Every arm began with a cold prompt cache. The first question of a chat costs a dearer model about $0.20 for the
  instructions and tools alone, and one asked within five minutes far less, so real costs depend on how people use it.
- `QuestionHoldUsd` was raised to $1.50 for every arm. At its usual $0.25 an investigation stops looking once it has cost
  that much, which a dearer model reaches after a few look-ups.

## Choosing the model by the question
How it works is in [proton.md](proton.md#which-model-answers). It was measured the same way and on the same day, with the
same questions and data; what counts as success was written before the runs. The new answers were read shuffled together
with one run each of Haiku's and Sonnet's, which came out as they had before, so the readers hadn't drifted.

| The 27 questions | Haiku alone | With the switch | Sonnet alone |
|---|---|---|---|
| Analytical answers that were usable | 26 of 45 | **36 of 45** | 42 of 45 |
| The other answers | 30 of 36 | 31 of 36 | 11 of 12 |
| With a wrong statement that matters | 5 of 81 | 3 of 81 | 1 of 57 |
| Cost of asking all 27 once | $0.16 | $1.76 | $3.62 |
| Median, slowest | 9.2 s, 26 s | 9.2 s, 48 s | 11.3 s, 52 s |

| 16 held-out questions, three runs | Haiku alone | With the switch |
|---|---|---|
| Usable | 34 of 48 (71%) | **42 of 48 (88%)** |
| With a wrong statement that matters | 5 | 0 |
| Cost of an answer | $0.005 | $0.072 |
| Median, slowest | 10 s, 28 s | 21 s, 43 s |

- **Where Sonnet took over, answers were as good as Sonnet's own:** 31 of 34 on the first set, 35 of 38 on the held-out one.
- **Everyday questions stayed on Haiku:** all 12 look-ups of the first set, and 12 of 12 fresh ones written for this. Of the
  other everyday ones, a morning brief moved once in three runs, for the forecast it looked at.
- **One aim was missed:** analytical answers were to come within 5 of Sonnet's 42, and came within 6. What is missing are
  questions that never moved (5 usable of 11): ones answered from one or two lists, such as which two projects to push
  next month, or who owes the most and pays late. Nothing in what they look up tells them from an everyday question, and a
  rule made to catch these few would be guessing at words, so it was left.
- Nobody was shown anything they may not see, no answer was lost to the switch, and none fell back.
- The held-out set was planned for one run, which came out 13 against 12 of 16: too few to tell. Two more were added for
  both, and all three count here.
