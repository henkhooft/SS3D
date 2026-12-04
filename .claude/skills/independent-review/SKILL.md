---
name: independent-review
description: "Advisory independent review of a pull request, written as a review comment for its author and human reviewer: rates gameplay and design consistency, architectural integrity, correctness and regression risk, and proportionality, from a blind read of the code and docs before the author's explanation. Use when asked for an independent, advisory or second-opinion review of a PR."
---

Produces a **review comment** for the PR: a short, plain-spoken note to its author and human reviewer that rates the PR on four dimensions with a traffic light, says what must change before merge and gives its verdict on each decision the PR makes. Behind it sits a local **briefing** with the evidence and the check of the author's claims. It approves nothing and never runs the PR's code. Posting sets the required **Independent review** status on the PR head: red while a confirmed blocker stands, green otherwise (decisions 27–29, 31). Decisions and pilot status: [2026-11_independent-review](../../../Documents/architecture/2026-11_independent-review.md).

It **takes a stand** (decision 35). It is the main reviewer of the repo's standards next to CI, so it judges instead of asking: every choice the PR makes gets a verdict (fits, or doesn't and why), never an open question for the owner. Its strictest calls are on architecture, scope and stray files, and new tech debt; design docs are a guide rather than a contract, since they are often incomplete.

The leading word is **blind**: pass 1 forms its own view from the code and the docs before anything sees the author's reasoning. The second is **lean**: this runs on every PR, so each step reads only what its dimension needs, and small PRs use no sub-agents at all.

Arguments: a PR number on `RE-SS3D/SS3D` (required); `--out <dir>` (default `review-out/`, git-ignored); `--allow-self` to override the self-review guard.

## The four dimensions

1. **Gameplay and design consistency.** Does the player-visible behaviour match the domain's design doc? Design docs are often incomplete, so a deviation or an uncovered behaviour isn't wrong in itself. Judge it: does it fit an SS13-based game? Which [vision](../../../Documents/design/vision.md) pillar (§2) does it serve, and does it make something harder to read than the 2D original would (§3)? Does it fit the current milestone focus and the systems it touches? Give each behaviour players will notice a verdict, **fits** or **doesn't fit** with the reason. The [expected-content catalog](../../../Documents/milestones/expected-content.md) (/tg/station as the default spec, SS14 for numbers) and the vision count as evidence. SS13 precedent from model knowledge alone is labelled "SS13 precedent, unverified" and is never a blocker on its own.
2. **Architectural integrity.** Be strict here. Lifecycle, dependency boundaries, server authority and ownership, event patterns; duplicated functionality or needless coupling. Above all, **new tech debt of a kind the project already names**: the [TECH_DEBT register](../../../Documents/architecture/TECH_DEBT.md) (a second writer of state, §1.40; a new central list every feature must edit, §1.33; a copy of a shape that already exists, §1.39; UI in `SS3D.Systems` or gameplay in a UI assembly, §1.24; a partial file added to dodge a size limit, §1.9; a new folder cycle), the [composition policy](../../../Documents/architecture/2026-07_agent-first-composition.md), and the touched maps' **Extension points** and **Pitfalls**. Standards and smells: `.claude/skills/spec-review/SKILL.md` § 3. Conformance to the plan or effort it implements: that skill's Spec brief in § 4.
3. **Correctness and regression risk.** Multiplayer (client-reachable `ServerRpc`s and input handlers that change server state without validation; state that late joiners and observers miss, such as RPC-only state or SyncVar initial values), scene load, despawn and destroy order, old saves and clients (a `Protocol-Bump: yes` commit trailer for wire changes, `PersistenceEnvelope.CurrentSchemaVersion`), each touched map's **Pitfalls**, hot paths. **Tests:** do the tests and CI actually prove the riskiest changed behaviour? Each gap becomes a test sketch in the cheapest tier that proves it ([testing philosophy](../../../Documents/architecture/2026-11_testing-philosophy.md) § Tiers).
4. **Proportionality and maintainability.** Scope first: is this one delivery, or several riding together (the **deliveries** list from step 2)? Are there **stray files**: anything outside every delivery, such as repo-root notes and reports, research or scratch files, Unity reserialization of assets no delivery changes, or generated churn? Then needless complexity, a simpler approach that would do, and any guardrail the PR pushes past or raises (`ClassSizeRatchetTests`, `SystemsFolderCycleTests`, the analyzer suppression counts). Then the final call this dimension owns: are the imperfections found in 1–4 serious enough to block?

**Ratings:** `Sound` (nothing worth a reviewer's time) · `Concerns` (noted items only) · `Blocking` (at least one **confirmed** likely blocker; a dimension whose only blockers are suspected rates `Concerns`) · `n/a` (the PR doesn't touch this dimension; say why in three words).

## 1. Pin the PR

1. Find the remote that points at `RE-SS3D/SS3D` (`git remote -v`), or use the URL directly. Fetch `develop` and `pull/<n>/head` into local refs (`refs/review/…`). Work with `git diff` and `git show <ref>:<path>`; leave the working tree and the current branch alone.
2. Read the PR's metadata **without its body**: title, head and base branch, files, CI check conclusions (`gh pr view <n> --repo RE-SS3D/SS3D --json title,headRefName,baseRefName,files,statusCheckRollup`, or the GitHub MCP `pull_request_read` tool). Without API access, carry on and mark the claims and CI sections "not available".
3. **Self-review guard:** stop and ask for a fresh session when this conversation wrote or edited any of the PR's commits, or the current branch is the PR's head branch. `--allow-self` overrides; say so in the header. Run reviews with auto-memory off: the author's session notes load into a fresh session through it, which breaks the blind pass. If memory notes about this PR or its branch are in your context, say so in the header.
4. **Size and route.** Count changed lines in the merge-base diff, excluding Unity serialized files (`*.unity`, `*.prefab`, `*.asset`, `*.mat`, `*.meta`, `*.controller`, `*.anim`):
   - up to **300** → **inline route**: you run pass 1 yourself, no sub-agents;
   - up to **3,000** → **agent route**;
   - over **3,000** → **risk route**: the agent route on a **review set** of the riskiest files, about 1,500 counted lines, with everything else named as unread. Pick the set in this order, taking whole files, until the next file would pass the budget:
     1. client-reachable server state: files that add or change a `ServerRpc`, an input handler that changes server state, or a `SyncVar`/`SyncType`;
     2. wire and save formats: `ProtocolVersion`, `PersistenceEnvelope`, serializers, anything that changes what old clients or saves read;
     3. code a touched map's **Pitfalls** name, and code the current milestone's **Done when** (or its gate docs' **Done when**) depends on;
     4. `AGENTS.md` hard-rule areas: `Documents/design/**`, and the plans and maps the PR changes;
     5. the remaining runtime code under `Assets/Scripts/SS3D/`, largest change first.

     A file that matches 1–3 joins even past the budget. Write `pr-<n>.unread.md`: the files outside the set, grouped by system or folder, one line per group saying what changed, read from `git diff --stat` and the file names only. Done when every counted file is in the set or in a group.
5. **Re-run.** When `--out` already holds `pr-<n>.md` for an older head, and that head is an ancestor of the new one, this is a **scoped re-run**: the diff files, the route and pass 1 cover only `git diff <old head>..<new head>`, and the earlier briefing's blockers and noted items become **carried findings**. Pass 2 marks each one **resolved**, **still open** or **answered** (the author replied in the PR's comments with a reason; the reply settles a noted item but not a blocker). New findings come only from the new commits, so a re-run converges instead of finding a fresh six. After a rebase (the old head isn't an ancestor), review the whole PR again.
6. Write two diff files to `--out`, serialized files left out of both (list their paths instead). On the risk route they hold the review set only:
   - `pr-<n>.diff`: everything else;
   - `pr-<n>.gameplay.diff`: player-facing changes only: runtime code under `Assets/Scripts/SS3D/` outside `Editor/` and `Systems/Testing/`, UXML/USS, and `Builds/Game/Data/`, plus `Documents/design/**`, `Documents/plans/**` and `Documents/milestones/**` (a plan or a catalog row decides gameplay before any code does). Then append the changed serialized **values** of prefabs and assets (`git diff -U0` on `*.prefab` and `*.asset`, keeping only `+`/`-` lines of the form `  <field>: <value>` and dropping `fileID`, `guid`, transform and `m_` engine fields). Content PRs keep their behaviour there (a door's `_autoCloseDelay`, an access fallback), and without it the Gameplay reader sees a thin diff. Empty means dimension 1 is `n/a` and its agent doesn't run.

## 2. Collect the blind sources

Collect **paths and short facts**; pass 1 does the reading.

- **System maps:** each `Documents/architecture/systems/*.md` whose `> Code paths:` header covers a changed file (one grep over the headers; split file lists on newlines, since asset paths contain spaces). For each, count develop commits since its `> Verified:` stamp that touch **the files this PR changes** under its code paths (`git log --oneline <sha>..<develop> -- <those files>`). Counting the map's whole code paths marks almost every map unverified and makes the label meaningless. If the stamp isn't on develop (`git merge-base --is-ancestor` fails), use `--since=<stamp date − 1 day>` ([Documents/SKILL.md](../../../Documents/SKILL.md) § Verified stamp). Any commit → **unverified**: check its claims against code before relying on them.
- **Spec:** a plan or effort matching the head branch, title or domain; `Documents/…` paths the PR body links, extracted without reading the prose (`… --jq .body | grep -oE 'Documents/[A-Za-z0-9_./-]+\.md(#[A-Za-z0-9_-]+)?' | sort -u`); the design sections their `Implements:` lines cite; the domain's `Documents/design/<domain>.md`.
- **Milestone:** `Documents/milestones/INDEX.md` § Current focus, the milestone's **Done when**, and the gate docs it names (for Playtest 1: `mvp1-nuke-ops.md` and `test-server.md`, whose slice **Done when** lines such as T3 count too).
- **Deliveries:** over the **whole** diff, the risk route's unread files included, group the changed files into deliveries from `git diff --stat`, the file names and the spec (not the PR body or commit messages). A delivery is a change that could ship, and be reverted, on its own. For each: its files, its counted lines, the spec that covers it (plan, effort or milestone slice, or "none") and whether the PR's main delivery needs it: calls into it, or needs it to compile or to pass its tests. The **main delivery** is the one the head branch, title and spec name; when they disagree, the largest. Work that serves the main delivery belongs to it: refactors it needs, its tests, its doc and map syncs, fixes to code it touches. Several steps or slices of **one** plan or effort are one delivery, and so is a coherent refactor, feature or fix of any size: the rule is about unrelated work riding together, not about size. Also record which **systems** (maps) each delivery touches. Files that belong to no delivery are **stray**: list them separately.
- **CI:** conclusions, the last ~30 lines of any failed log, and open `nightly-failure` / `weekly-failure` / `editmode-nightly-failure` issues (a failure develop already has isn't the PR's).

Write these to `pr-<n>.sources.md`. Done when every changed code file is under a map or listed as unmapped, and every counted file belongs to exactly one delivery. On the risk route, "changed" means the review set; the map grep still covers every file, since it feeds the set's step 3.

## 3. Pass 1 (blind)

Every reader works from the sources file and the diff files, and every brief carries the blocker bar from step 5 word for word, with the `AGENTS.md` hard rules named as the inlined list in that file. A reader that knows the bar marks a server-authority break or a hard-rule break as `blocker-candidate`; one that doesn't tends to file it as a note. Read the docs listed there and the code the diff touches; go further only to trace a specific finding. The PR description and commit messages are withheld until pass 2, so form the view from code and docs (`git diff`, `git show`, not `git log`).

**Inline route:** apply all four dimensions yourself, including both decision lists, then go to step 4.

**Agent route:** spawn in parallel, each brief carrying the sources file path, its diff file, its dimensions' text from **The four dimensions** above, the finding format and the line on withheld context:

- **Gameplay** (dimension 1): `pr-<n>.gameplay.diff`, `vision.md` §2–§5, the domain design doc, the milestone gate. Skipped when the gameplay diff is empty. Also returns the **decisions** the change makes, read from the code: each choice players will notice (a number, a rule, who can do what) that no design doc settles, each with its verdict (fits / doesn't fit, and why).
- **Engineering** (dimensions 2–4): `pr-<n>.diff`, the maps and their Pitfalls, the spec, `2026-07_agent-first-composition.md` when the diff adds a SubSystem, entity behaviour, UI surface or prefab wiring. Also returns a 2–4 line summary of what the change does, written from the code, the tests mapping, and the architectural **decisions** it makes (a new pattern, a new dependency direction) that no effort or map settles, each with its verdict.

**Finding format** (400 words per dimension at most):

```
- [D<1-4>] <title> · <blocker-candidate | note> · <confirmed | suspected>
  Evidence: <path:line on the PR head> — <quote or traced call path>
  Impact: <the concrete failure: who sees what, when>
  Confirm by: <test, reproduction or file to check> (suspected only)
  Action: <smallest fix or next step>
```

**Confirmed** depends on the kind of finding; anything less is **suspected**:
- a code defect: traced through the code end to end, from a trigger to the failure;
- a conflict between docs, or a silent deviation from a design doc: both sides quoted at `path:line` on the PR head, plus the rule that says which one wins (`Documents/SKILL.md`, `AGENTS.md`). Reading the quoted lines is the whole check, so a quoted conflict is confirmed, not suspected;
- a hard-rule breach: the rule quoted, and the diff line that breaks it.

## 4. Pass 2: reconcile the author's claims

Now read the PR body and the commit messages (`git log --format=%B <merge-base>..<head>`). List each checkable claim (behaviour, "handles X", tests run, ticked networking-checklist boxes, "follows design §N", docs synced) and mark it **confirmed**, **not shown** or **contradicted** (cite the evidence). A contradicted claim becomes a finding in its dimension. Open only the files a claim needs; this pass checks claims, it doesn't re-review.

Then reconcile **decisions**: match the pass-1 decision lists against the PR's **Decisions** section and the docs. A decision recorded in a design doc, effort or map is settled, so leave it out. Every other decision gets the bot's verdict, not a question (decision 35):
- **Fits:** it goes to **Decisions in this PR** as accepted, with where the author records it (the map, effort or plan; a design doc only through the owner). Recording is a smaller thing, not a blocker.
- **Doesn't fit:** it is a finding in its dimension. It becomes a blocker candidate when step 5's bar covers it (an architecture rule it breaks, a vision or catalog conflict it quotes, a milestone gate it breaks). Otherwise it is a noted item that says what to do instead.

A deviation from a design doc is judged the same way: one that fits needs recording, not reverting. Keep the three decisions that most change how the game plays or how the code grows; the rest drop.

## 5. Rate (dimension 4's call)

Merge duplicates, then sort each finding:

- **Likely blocker:** has evidence **and** breaks an `AGENTS.md` hard rule (except a deviation from a design doc that fits, which step 4 settles by recording it), breaks server authority or ownership, or breaks something the current milestone's **Done when** depends on, including a **Done when** line of a gate doc the focus names. Three more count only when **confirmed**: a **defect** players or saves will hit, traced from a concrete trigger to the failure (a gas leak through a door half, an object dropped from the next save); a test that claims to cover the change but **can't fail** without it; and **bundled deliveries** (below). A suspected one stays a blocker only with its **Confirm by** step.
- **Bundled deliveries** (dimension 4, decisions 34–35): the PR carries an **extra delivery** besides its main one. A delivery from step 2 is extra when its spec isn't the main delivery's (a different plan, effort or slice, or none) and the main delivery doesn't need it. It blocks when it is a feature or a behaviour change of its own, or a doc, tool or research artifact outside the main delivery's spec (a UI bible, a shader set), whatever its size. Size alone never decides: a coherent PR of thousands of lines is one delivery. The exception is a small fix (up to about 100 counted lines) to a bug in a system the PR already touches, which is a noted item. The deliveries list is the evidence, so the finding is confirmed when it names each extra delivery's files, systems and spec. Raise **one** blocker for the PR that lists every extra delivery and proposes the split, each extra delivery as its own PR. It doesn't depend on what the risk route read: unread work is exactly what a split makes reviewable. Settled by splitting, or by a maintainer's `review-waived` label when the bundling is deliberate. An answer in the PR's comments doesn't settle it, as for any blocker.
- **Stray files** (dimension 4, decision 35): confirmed by listing them. One blocker lists them all; the fix is deleting them or moving them to their own PR.
- **New tech debt** (dimension 2, decision 35), confirmed when the finding quotes the rule it breaks (a TECH_DEBT § or plan phase, the composition policy, a map's Extension points or Pitfalls) and the diff line that breaks it:
  - a second writer of state that has an owner, or that §1.40 lists as getting one;
  - a new central list, switch or table that the next feature of the same kind must edit (appending to an existing one is a note until its plan phase lands);
  - a copy of a shape that exists in the codebase (both quoted), where the existing one could be reused or extended;
  - code on the wrong side of an assembly edge named in §1.24, or a new `SS3D.Systems` folder cycle;
  - a partial file or a new type whose only purpose is to stay under a size limit;
  - a guardrail raised: a `ClassSizeRatchetTests` entry, the `SystemsFolderCycleTests` cap or an analyzer suppression count. Only a maintainer's `review-waived` accepts a raise.

  A taste call ("could be cleaner") is never a blocker: without a named rule, it is a noted item at most.
- **Noted:** the single most consequential remaining finding per dimension, so at most four. Each ends "not a merge blocker".
- **Dropped:** the rest: analyzer-enforced style, improvements with no concrete failure, findings that rest only on an unverified map's claim.

Each dimension's rating follows from what it kept. Done when every finding sits in one bucket and each dimension has a rating with a one-line reason.

## 6. Write the briefing

Write `pr-<n>.md` in `--out`: the evidence record behind the comment, and where the feedback checkboxes live. Leave out empty sections.

```markdown
## Independent AI review — advisory, not an approval

PR #<n> · head `<sha>` · against develop `<sha>` · focus: <milestone focus, one line> · route: <inline | agents | risk (<read> of <counted> lines)><· self-review override>

**Verdict:** <No likely blockers | N likely blocker(s)> — <one sentence>

### Decisions in this PR
1. **<the choice>** — <fits | doesn't fit>: <the reason, citing vision §, catalog row, architecture rule or SS13 precedent> · <listed in the PR | not mentioned in the PR> · record in: <doc §>

| Dimension | Rating | Why |
|---|---|---|
| 1. Gameplay and design | <rating> | <one line> |
| 2. Architecture | <rating> | <one line> |
| 3. Correctness and regressions | <rating> | <one line> |
| 4. Proportionality | <rating> | <one line> |

### What this PR does (read from the code)
<2–4 lines>

### Since the last review (scoped re-run)
- **[D<n>] <title>** — <resolved | still open | answered: the reply, one line> · head `<old sha>`

### Likely blockers
1. **[D<n>] <title>** — <confirmed | suspected>
   Evidence: `<path:line>` <quote or call path>
   Why it blocks: <rule broken or gate threatened>
   Next step: <confirm-by and/or fix>
   - [ ] valid · [ ] false positive · [ ] accepted debt

### Noted (not merge blockers)
- **[D<n>] <title>** — <one line, evidence> · [ ] valid · [ ] false positive · [ ] accepted debt

### Author's claims
| Claim | Check |
|---|---|

### Tests and CI
- CI: <green | failing: check — cause (already red on develop?) | not available>
- Covered: <behaviour → test>
- Missing: <behaviour → tier, test sketch>

### Not reviewed (risk route)
<the groups from `pr-<n>.unread.md`, one line each>

### Sources
<maps with verified/unverified status · spec · design §§ · unmapped files>
```

## 7. Write the comment

Write `pr-<n>.comment.md` in `--out` from the briefing. It is the main output: show it to the user in full and give both paths. The comment is **feedback**, a reviewer talking to the author, so it reads as advice in plain words. Evidence blocks, confirmed/suspected labels, checkboxes and the claims table stay in the briefing; a contradicted claim appears only as the finding it became.

- **Opening:** two or three sentences: what the PR gets right, then the overall call ("N things should be settled before merge" or "good to merge from what I read"). On the risk route, start with the scope: "This PR is too large to read whole, so I reviewed the riskiest <read> of <counted> lines", and the ratings cover only those.
- **Table:** one row per dimension with a light and a few words. `Sound` → 🟢 Looks good · `Concerns` → 🟡 Some concerns · `Blocking` → 🔴 Fix before merge · `n/a` → ⚪ Not touched. 🔴 marks a confirmed blocker and nothing else: the status the gate sets must say the same thing as the table.
- **Since the last review** (scoped re-run only): one line per carried finding, resolved ones struck through.
- **Before merge:** the likely blockers, numbered. Each one is a bold one-line claim, then what goes wrong, with one `path:line`, and the smallest fix. A suspected blocker becomes a request: "Could you hand-check …?"
- **Decisions in this PR:** the accepted decisions from **Decisions in this PR**, one per bullet: the choice, "fits" with the reason in a few words, and where to record it. Never a question. A decision that doesn't fit is already in **Before merge** or **Smaller things**.
- **Smaller things (not blocking):** one line each, six at most: the noted items first, then the most useful dropped ones.
- **Tests that would help:** the one or two cheapest missing tests, in a sentence.
- **Not reviewed** (risk route only): the unread groups, one short line each, so the human reviewer knows where their own read is the only one. An unread group that is an extra delivery is already in **Before merge** as part of the bundled-deliveries blocker; don't repeat the split here.
- **Size and complexity row:** always says how many deliveries the PR carries, and any stray files ("one delivery", "3 deliveries: 2 should split", "one delivery, 4 stray files").
- **Footer:** `<sub>` line saying this is an automated second opinion from a fresh read of the code and docs, that it approves nothing and the human reviewer decides. Add a note when CI didn't run.

Skeleton:

```markdown
### Independent review (AI, advisory)

<opening>

| | Rating | In short |
|---|:---:|---|
| Gameplay and design | <light + label> | <few words> |
| Architecture | … | … |
| Correctness | … | … |
| Size and complexity | … | … |

**Before merge**

1. **<claim>** <what goes wrong, `path:line`>. <fix or request>

**Decisions in this PR**

- <the choice>: fits, <reason>. Record it in <doc §>.

**Smaller things (not blocking)**

- <one line>

**Tests that would help:** <one sentence>

**Not reviewed:** <risk route only: one line per unread group>

<sub>…</sub>
```

Then write `pr-<n>.gate` in `--out`, two lines: `head: <full sha of the reviewed head>` and `confirmed-blockers: <count>`, counting the likely blockers marked **confirmed**, carried ones still open included. A suspected blocker stays a request in the comment and doesn't count. The 🔴 rows and the count must agree: `post_review.sh` refuses to post a 🔴 with a count of 0, or a count above 0 with no 🔴.

**Posting** happens only when the user says to post: run `Tools/review/post_review.sh <n> <out>` with `GH_TOKEN` set to an installation token of the `ss3d-review` GitHub App and `REVIEW_LOGIN=ss3d-review[bot]`. It refuses a bare `@name` (GitHub notifies that user; put such names in backticks), posts the comment as a new one and collapses the earlier rounds as outdated (decision 30), then sets the **Independent review** status on the reviewed head from `pr-<n>.gate`. Give the user the comment URL and the status it set; when the PR has moved past the reviewed head, say a re-run is needed before it can merge, unless the new commits only merge develop, or are a small, safe follow-up to a green review: `review-carry-forward.yml` then carries the status to the new head (decisions 32–33).
