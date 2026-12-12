---
name: independent-review
description: "Independent review of a pull request, written as a review comment for its author and human reviewer: a blind read of the code and docs, then the author's claims; rates gameplay fit, architecture, correctness and scope, gives a verdict on every decision the PR makes, and blocks on bugs, authority breaks, work too large to review, stray files and named tech debt. Use when asked for an independent, advisory or second-opinion review of a PR."
---

Produces a **review comment** for the PR: a short, plain-spoken note to its author and human reviewer, backed by a local **briefing** with the evidence. It rates four dimensions with a traffic light, lists what must change before merge, and gives a **verdict** on each decision the PR makes. It approves nothing and never runs the PR's code. Posting sets the required **Independent review** status on the PR head: red while a confirmed blocker stands, green otherwise. Why each rule exists: [2026-11_independent-review](../../../Documents/architecture/2026-11_independent-review.md).

Leading words:
- **Blind:** form your own view from the code and docs before reading the author's reasoning (PR body, commit messages, memory notes about the PR).
- **Stand:** the review is the repo's main keeper of standards next to CI. Every choice gets a verdict, every finding lands in a bucket. Its strictest calls are on correctness, architecture and new tech debt.
- **Converge:** re-runs on the same PR should reach the same calls. Block only on what [The bar](#the-bar) names; judgement without a named rule is a note at most.

Arguments: a PR number on `RE-SS3D/SS3D` (required); `--out <dir>` (default `review-out/`, git-ignored); `--allow-self` to override the self-review guard; `--as-of <sha>` and `--head <sha>` for the [regression set](../../../Documents/architecture/2026-11_independent-review.md#regression-set).

## The four dimensions

1. **Gameplay fit.** Does the player-visible behaviour belong in an SS13-based game? Judge against the [vision](../../../Documents/design/vision.md) (§2 pillars, §3 readability), the [expected-content catalog](../../../Documents/milestones/expected-content.md) (/tg/station as default spec, SS14 for numbers), the domain's design doc and the milestone focus. Design docs are thin and any PR may edit them: a doc edit that only makes the doc describe the code, with no SS13 case, doesn't fit. Label SS13 precedent from memory as "unverified". This dimension **highlights, it doesn't block**: its worst rating is `Concerns`. A gameplay change that is also a defect is a Correctness finding.
2. **Architecture.** The strict dimension. Lifecycle, dependency boundaries, server authority and ownership, event patterns, duplication, coupling; conformance to the plan or effort the PR implements (standards: `.claude/skills/spec-review/SKILL.md` §3–4). Above all, **new tech debt of a kind the project already names** (bar item 8), from the [TECH_DEBT register](../../../Documents/architecture/TECH_DEBT.md), the [composition policy](../../../Documents/architecture/2026-07_agent-first-composition.md), and the touched maps' Extension points and Pitfalls.
3. **Correctness.** Client-reachable state changes without server validation; state late joiners and observers miss; scene load, despawn and destroy order; hot paths; touched maps' Pitfalls; old saves and clients (`Protocol-Bump: yes` trailer for wire changes, `PersistenceEnvelope.CurrentSchemaVersion` for save changes). **Tests:** do they prove the riskiest changed behaviour? Each gap becomes a sketch in the cheapest tier that proves it ([testing philosophy](../../../Documents/architecture/2026-11_testing-philosophy.md) § Tiers).
4. **Scope and size.** Is this one **delivery** (a change that could ship and be reverted on its own; its refactors, tests and doc syncs belong to it), or several riding together? Any **stray** files? Needless complexity? Could this review read the PR properly? A bundle of unrelated work is a noted item with a suggested split; it blocks only through bar item 6. Class-size growth is the **Class size** check's to block, not this review's.

**Ratings:** `Sound` (nothing worth a reviewer's time) · `Concerns` (noted items, or only suspected blockers) · `Blocking` (at least one **confirmed** blocker) · `n/a` (not touched; say why in three words).

## Verdicts

A decision is a choice players will notice (a number, a rule, who can do what) or a choice in the code (a new pattern, a new dependency direction) that no design doc, effort or map already settles. Each gets one:
- **Fits:** the reason in a few words (vision §, catalog row, architecture rule or SS13 precedent), and where the author records it: design doc for gameplay, map, effort or plan for code.
- **Doesn't fit:** a finding in its dimension, sorted by [The bar](#the-bar), saying what to do instead.

The comment carries verdicts only; the owner overrides one when they disagree.

## The bar

Every reader you brief gets this section word for word, plus the `AGENTS.md` hard rules: a reader that doesn't know the bar files a blocker as a note.

### Blockers

Each names what makes it **confirmed**. Anything less is **suspected**: it becomes a hand-check request with a **Confirm by** step and doesn't count toward the gate.

1. **Server authority or ownership broken.** Confirmed when the call path from client input to server state is traced.
2. **A milestone gate broken:** something the current milestone's **Done when** (or a gate doc's **Done when** line) depends on. Confirmed when the gate line and the breaking code are quoted.
3. **An `AGENTS.md` hard rule broken.** Confirmed when the rule and the diff line are quoted. Its **Scope** and **Gameplay** sections don't count here.
4. **A defect players or saves will hit.** Confirmed when traced from a concrete trigger to the failure. A wire or save change without its `Protocol-Bump: yes` trailer or schema bump is one.
5. **A test that can't fail** without the change it claims to cover. Confirmed when the reason is traced.
6. **Too large to review.** Even with as many readers as the PR warranted, a substantial share of its runtime code (`Assets/Scripts/SS3D/` outside `Editor/`, `Tests/`, `Systems/Testing/`) stayed unread, enough that bugs could get in with only the human approver reading it. Confirmed by the unread list. Raise **one** blocker that sizes the unread code and proposes a split along the deliveries, plan steps or systems.
7. **Stray files:** files that belong to no delivery (repo-root notes, research or scratch files, Unity reserialization of assets no delivery changes, generated churn). Confirmed by listing them; one blocker lists them all.
8. **New tech debt of a named kind.** Confirmed when the finding quotes the rule (TECH_DEBT §, plan phase, composition policy, a map's Extension points or Pitfalls) and the diff line that breaks it:
   - a second writer of state that has an owner, or that TECH_DEBT §1.40 lists as getting one;
   - a new central list, switch or table the next feature of the same kind must edit (§1.33); appending to an existing one is noted until its plan phase lands;
   - a copy of a shape the codebase already has (§1.39), both copies quoted, where the existing one could do the job as is or with one added parameter; mere resemblance is noted;
   - code on the wrong side of an assembly edge §1.24 names, or a new `SS3D.Systems` folder cycle;
   - a partial file or new type whose only purpose is to stay under a size limit (§1.9);
   - a raised guardrail: the `SystemsFolderCycleTests` cap or an analyzer suppression count.

Two kinds, counted apart in the gate file:
- **Fix required** (items 1, 2, 4, 5): bugs. Only a fix settles them; `review-waived` is refused while one stands. When the author shows the traced failure can't happen, the re-run checks it and drops it if the reply holds.
- **Waivable** (items 3, 6, 7, 8): a fix settles them, or a maintainer's `review-waived` label accepts them.

An answer in the PR's comments settles a noted item, not a blocker.

### Noted and dropped

- **Noted:** the most consequential remaining finding per dimension, four at most, each ending "not a merge blocker".
- **Dropped:** analyzer-enforced style, improvements with no concrete failure, findings that rest only on a map with commits to its files since its `Verified` stamp that you didn't check against code.
- **Accepted debt stays noted:** a finding a touched map, effort, plan or TECH_DEBT entry already records as accepted or scheduled cites that record.

## Steps

1. **Pin the PR.** Fetch `develop` and `pull/<n>/head` into local refs and work through `git diff` / `git show`, leaving the working tree and branch alone. Read the PR's metadata (files, CI conclusions) but **not its body** yet.
   - **Self-review guard:** stop and ask for a fresh session when this conversation wrote any of the PR's commits or you are on its head branch, unless `--allow-self` (say so in the header). Note in the header any memory notes about the PR in your context.
   - **`--as-of <sha>`** replays against develop as it was then: that commit stands in for `develop` everywhere (code, docs, `AGENTS.md`, milestone focus, map stamps), so the PR is held to its own base's rules. This skill and the registers the bar cites come from the working tree. Skip CI and re-run checks, and say "as of `<sha>`" in the header. **`--head <sha>`** reviews that commit of the PR.
   - **Scoped re-run:** when `--out` holds `pr-<n>.md` for an older head that is an ancestor of the new one, review only the new commits, and carry the earlier blockers and notes as **carried findings** for pass 2 to mark resolved, still open or answered. After a rebase, review the whole PR.
2. **Gather the blind sources** into `pr-<n>.sources.md`: the system maps whose `> Code paths:` cover changed files (unverified if develop has commits to those files since the map's stamp), the plan, effort or design sections the PR implements, the milestone focus and its gate docs, the **deliveries** (grouped from the diff and the spec, not from the PR's prose) with stray files listed, and CI with any open `nightly-failure` issues (a failure develop already has isn't the PR's). Done when every changed file is in a delivery or listed as stray.
3. **Pass 1 (blind).** Read the diff and the sources, and go further only to trace a finding. Choose how to staff it by the PR's size and risk: alone for a small change, sub-agents when one reader would skim. In the pilot one reader holding every dimension of a large diff under-rated blockers, and a review that went inline on a mid-sized PR missed one. A natural split is **Gameplay** (player-facing diff, vision, catalog, design doc) apart from **Engineering** (the rest), with more Engineering readers by system on large PRs so a call path stays with one reader. Sub-agent briefs carry the sources, their diff slice, their dimensions, [Verdicts](#verdicts), [The bar](#the-bar), the finding format, and no author rationale. Read the riskiest code first (client-reachable server state, wire and save formats, Pitfalls and milestone-gate code, lifecycle and shared state). Whatever goes unread, list in `pr-<n>.unread.md` grouped by system with a line on what changed.
4. **Pass 2: the author's claims.** Now read the PR body and commit messages. Mark each checkable claim **confirmed**, **not shown** or **contradicted** (a contradicted claim becomes a finding). Match your decisions to the PR's **Gameplay decisions** and **Code decisions** sections: one already recorded at the merge base is settled; keep the three that most change how the game plays or the code grows, each marked "listed in the PR" or "not mentioned in the PR".
5. **Sort.** Merge duplicates, put every finding in a bucket of the bar, and give each dimension a rating with a one-line reason.

Finding format (for readers and the briefing):

```
- [D<1-4>] <title> · <blocker-candidate | note> · <confirmed | suspected>
  Evidence: <path:line on the PR head> — <quote or traced call path>
  Rule: <the bar item, and the doc rule it rests on>
  Impact: <who sees what, when>
  Confirm by: <test, reproduction or file to check> (suspected only)
  Action: <smallest fix or next step>
```

## Outputs

**Briefing** `pr-<n>.md`: the evidence record. Header `## Independent AI review — advisory, not an approval` with PR, head and develop shas, milestone focus and how it was staffed; the verdict line; the dimension table; what the PR does (read from the code); deliveries and stray files; decisions; carried findings on a re-run; blockers and noted items in the finding format, each with `[ ] valid · [ ] false positive · [ ] accepted debt` checkboxes; the claims table; tests and CI (covered, missing with a sketch); what wasn't reviewed; sources with map verified status.

**Comment** `pr-<n>.comment.md`: the main output. Show it to the user in full and give both paths. It is **feedback**, a reviewer talking to the author in plain words; evidence blocks, labels, checkboxes and the claims table stay in the briefing.
- **Opening:** two or three sentences: what the PR gets right, then the overall call. When part of it went unread, say how much was reviewed first, since the ratings cover only that.
- **Table:** one row per dimension. `Sound` → 🟢 Looks good · `Concerns` → 🟡 Some concerns · `Blocking` → 🔴 Fix before merge · `n/a` → ⚪ Not touched. 🔴 marks a confirmed blocker only, so the table and the gate agree. Gameplay fit is never 🔴. The Scope row counts deliveries and stray files.
- **Before merge:** the blockers, numbered: a bold one-line claim, what goes wrong with one `path:line`, the smallest fix. A suspected blocker is a request ("Could you hand-check …?").
- Then **Decisions in this PR** (accepted ones), **Smaller things** (six at most), **Tests that would help** (one sentence), **Not reviewed** (when anything was unread), and a `<sub>` footer: an automated second opinion from a fresh read, approves nothing, the human reviewer decides; note it if CI didn't run. Leave out empty sections; on a re-run, start with **Since the last review**, resolved items struck through.

Skeleton:

```markdown
### Independent review (AI, advisory)

<opening>

| | Rating | In short |
|---|:---:|---|
| Gameplay fit | <light + label> | <few words> |
| Architecture | … | … |
| Correctness | … | … |
| Scope and size | … | <deliveries, stray files> |

**Before merge**

1. **<claim>** <what goes wrong, `path:line`>. <fix or request>

**Decisions in this PR**

- <the choice>: fits, <reason>. Record it in <doc §>.

**Smaller things (not blocking)**

- <one line>

**Tests that would help:** <one sentence>

**Not reviewed:** <one line per unread group>

<sub>…</sub>
```

**Gate** `pr-<n>.gate`, three lines:
- `head: <full sha of the reviewed head>`
- `confirmed-blockers: <count>`: confirmed blockers, carried ones still open included; suspected don't count.
- `fix-required: <count>`: how many of those are items 1, 2, 4 or 5.

`post_review.sh` refuses to post a 🔴 with a count of 0, or a count above 0 with no 🔴.

## Posting

Post only when the user says to: run `Tools/review/post_review.sh <n> <out>` with `GH_TOKEN` set to an installation token of the `ss3d-review` GitHub App and `REVIEW_LOGIN` set to its login (`dr-slopmop[bot]`). Put any `@name` in backticks; the script refuses a bare one. It posts a new comment, collapses earlier rounds and sets the status from the gate. Give the user the comment URL and the status. If the PR has moved past the reviewed head, say a re-run is needed, unless the new commits only merge develop or are a small, safe follow-up to a green review (`review-carry-forward.yml` carries the status then).
