---
name: Perf trend tracking
overview: "Tier 1: a nightly fixed 4-client perf scenario on the self-hosted runner whose ServerPerf/ClientHealth numbers go into a history on the perf-history branch, with a perf-regression issue on large repeated regressions. Tier 2: a weekly Development-build profiler capture of the same scenario, exported to the existing ranked markdown and diffed against last week."
todos:
  - id: trend-tool
    content: "[blind] Testing/performance/perf_trend.py (stdlib, python3 -I -B): parse (LogServer.json structured properties → point.json schema 1), detect, trend (TREND.md), diff (weekly markdown), refresh-fixture; test_perf_trend.py with trimmed real log and report fixtures; PR workflow that always runs and skips the step on path mismatch (class-size.yml pattern)"
    status: pending
  - id: opcodes
    content: "[blind] Systems/Testing: PerfCaptureAutomation.cs (wait_mark, profile_start/profile_stop, perf_inject clamped 0–50 ms server-only) and ClientWanderAutomation.cs (wander <s> <seed> via a virtual Keyboard + QueueStateEvent on yield null; interact_nearest via InteractionController.InteractInHand, emits InteractStats, Error below 80%); give_players <item> only if no console spawn-in-hand command fits; nothing allocates per frame"
    status: pending
  - id: harness
    content: "[blind] Testing/performance/run_perftest.sh (sources Testing/multiplayer/lib): fixture copy, marks/embarked and marks/breach, __DURATION__/__INJECT_MS__ fill, metrics sampling, busy check, --clients 4 --stagger 3 --graphical-client --dev --repeats --dry-run; fixtures/perf-station.json (frozen classic-ministation); scenario files with the D8 header; empty perf-epochs.txt; README section"
    status: pending
  - id: ci-tier1
    content: "[blind] Perf steps in the multiplayer-smoke-test job (schedule/dispatch only, dry_run forced with pr, proof/inject_ms/repeats inputs, calibration refuses 02:00–06:00 UTC, continue-on-error during shadow mode); perf-run and perf-point artifacts; report job reads PERF, writes point or failed stub to perf-history (concurrency perf-history-writer, rebase-retry 3×); Tools/ci/perf_issue.sh; budget.sh line"
    status: pending
  - id: docs-tier1
    content: "[blind] Testing philosophy D7 (nightly perf 14 min, weekly perf capture 15 min), D9 (perf-regression / perf-weekly and their close rule); AGENTS.md session-start line + TREND.md gh api path; networking-session-testing Tests (D10); logging.md Used by; 2026-07_unity-perf-ai-tooling.md Deferred list points here"
    status: pending
  - id: rig-tier1
    content: "[rig] First runs: virtual keyboard moves a body in a -nographics client (else owner question 3); InteractInHand entry[0] is pickup; hand run_perftest.sh green; dry-run dispatch on the runner; owner calibration dispatch (repeats=5)"
    status: pending
  - id: shadow
    content: "[rig] Shadow mode until 10 unflagged points: set f per primary metric, prune the allowlist, re-set the busy threshold if half the points are busy; then turn continue-on-error off"
    status: pending
  - id: proof
    content: "[rig] Injection proof on perf-history-proof with label perf-regression-test: two inject_ms=20 dispatches open the issue, three inject_ms=0 close it; delete the scratch branch"
    status: pending
  - id: exporter
    content: "[blind] ProfilerCaptureExporter.ExportFromCommandLine (-perfRaw dir of chunks, -perfOut, -perfScenario): LoadProfile each chunk, accumulate per marker, divide by frames; header names build type and the main-thread-only gap; EditMode ProfilerCaptureExporterFileTests (records 10 frames to two chunks, restores Profiler state, Assert.Ignore if a capture is loaded)"
    status: pending
  - id: ci-tier2
    content: "[blind] ClientAndServerBuildScript.BuildBothForPerf (Development) and perf-capture job in weekly-graphical.yml: game-ci with environment unity_tests, Library stash ~/.cache/ss3d/Library-perfdev, disk check, 1 graphical (1600×900, isolated XDG_CONFIG_HOME, Medium, 60 fps cap) + 3 headless clients, three profile segments, export in a batchmode editor, diff, commit to perf-history/weekly/<date>/, comment on the perf-weekly issue"
    status: pending
  - id: rig-tier2
    content: "[rig] Dispatch the weekly perf-capture job; check chunk rotation loads, .raw size and Development build time; owner pins the Weekly perf report issue; two consecutive scheduled weekly runs"
    status: pending
  - id: docs-sync
    content: "[blind] update-system-docs after each tier; on finish harvest this plan into networking-session-testing and logging maps and archive it"
    status: pending
isProject: false
---

# Perf trend tracking

## Implements

- **Milestone:** [test-server.md](../milestones/test-server.md) T3, which owns multiplayer performance ("8 clients on the test station get through a breach without hitching"). This plan doesn't prove that exit line: T3's 8-client check stays a Playtest 1 check. The plan only adds a standing regression signal under it. It is linked from T3's Links column, and the gate's dependencies are unchanged.
- **Effort it continues:** [2026-07_unity-perf-ai-tooling.md](../architecture/2026-07_unity-perf-ai-tooling.md), Deferred items "`Profiler.logFile` player / dedicated-server capture pipeline" and "Continuous `ProfilerRecorder` budgets / smoke thresholds". The second is replaced by trend detection on the existing log lines, not by `ProfilerRecorder` budgets.
- **Contracts:** [testing philosophy](../architecture/2026-11_testing-philosophy.md) D5, D7, D8, D9, D10, rules 1, 4, 6 and 7.
- **Design docs:** none. This is infrastructure, so /tg/station and SS14 are not oracles here, and no design doc section applies.
- **Deviations:**
  - From D9: `perf-regression` closes after 3 consecutive in-band runs, not on one green run, because the metrics carry run-to-run noise. D9 gets a note.
  - From the self-grill's own answer: the "new effort doc" is this plan. `Documents/SKILL.md` allows one HOW doc per piece of work, and the scenario header cites this plan.

## Starting state

- **Telemetry lines in player builds:** `ServerPerf` (once a minute; carries `p95Ms`, `tickDeficit`, `clients=`, `state=`) and `ClientHealth` (per remote client, once a minute), from `Systems/Rounds/ServerPerf.cs` and `Systems/PlayerControl/PlayerSubSystem.ClientHealth.cs` ([logging.md](../architecture/systems/logging.md) Playtest telemetry). Boot.unity caps the server at 60 fps (FishNet `_frameRate`).
- **Harness that holds a round:** `Testing/multiplayer/run_loadtest.sh` runs a dedicated server plus N headless clients through a round and samples server RSS and CPU. Its clients idle after embarking.
- **No client movement or interaction opcode for a headless player:** `walk_server_path` needs `WaitForEndOfFrame` and the host's `check_server_walk`, and it only runs under MPPM.
- **Profiler export is Editor-only:** `ProfilerCaptureExporter` exports the live Editor Profiler, main thread only. No file-load entry exists.
- **Nightly builds are release builds:** `BuildBothForCi`. `BuildPerformancePlayer` builds a Development player only.
- **One runner:** an N100 box runs the nightly (04:00), release (05:00) and weekly graphical (Sunday 02:17) jobs.
- **No history, trend or perf alert exists anywhere.**

## Owner questions

None of these block the build. Implementation follows each recommendation.

1. **Perf failures during shadow mode.** While shadow mode lasts (the first 10 unflagged points), do perf-only functional failures stay out of `nightly-failure`?
   - **Recommendation:** yes. They show as a `::warning::` in the job summary, with `continue-on-error`, so early `wander` flakiness can't hide real smoke failures. After shadow mode they go to `nightly-failure` like any other nightly failure (rule 7).
   - **Touches:** `ci-tier1`, `shadow`.
2. **The `unity_tests` environment.** Does it have a required-reviewer or branch rule that would stall a scheduled weekly job? This session couldn't read the environment settings.
   - **Recommendation:** assume no rule, since the scheduled nightly already uses it unattended.
   - **Touches:** `ci-tier2`.
3. **Blocking, and only asked if the rig shows the virtual keyboard doesn't move a body in a `-nographics` player.** Do you approve fallback (b)?
   - **Fallback (b):** a test-script seam that `HumanoidController.ProcessPlayerInput` reads, in gameplay code read every tick, with its own Pitfalls line.
   - **Recommendation:** approve it. Without it, Tier 1 measures the server only.
   - **If not approved:** Tier 1 ships server-only.
   - **Where the answer goes:** recorded here and in the decision log.
   - **Touches:** `opcodes`, `rig-tier1`.

## Design changes

None. No gameplay rule is added or revised.

## Decision log

Tags: `SS3D` means a repo doc or code settles it. `adaptation` means a repo precedent changed to fit. `taste` is a recommendation. `low-confidence` means the first rig runs or calibration settle it.

| # | Decision | Tag | Source |
|---|----------|-----|--------|
| 1 | The owner reads alerts. Agents check `perf-regression` at session start and work it through `diagnosing-bugs` | taste | AGENTS.md session-start line |
| 2 | One open `perf-regression` issue. Each regression run comments: out-of-band metrics with baseline and band, last-good/first-bad compare link, run links, TREND.md link, last 10 rows | taste | `Tools/ci/nightly_issue.sh` pattern |
| 3 | The issue closes after 3 consecutive in-band runs, on a new epoch, or by hand | taste | deviation from D9, noted in D9 |
| 4 | `Testing/performance/perf-epochs.txt` holds `<sha> <reason>` lines. A run's epoch is the latest listed ancestor. The file ships empty | taste | — |
| 5 | History lives on the orphan branch `perf-history`: `history.jsonl` plus a generated 8-column `TREND.md` of the last 30 runs. Agents read only TREND.md | taste | rule 6 |
| 6 | One verdict line per state (in band, building n/7, shadow n/10, REGRESSION, busy, dry run) | taste | rule 6 |
| 7 | The weekly report is deterministic, with no LLM in CI. Reports and diff go to `perf-history/weekly/<date>/` plus a comment on the `perf-weekly` issue. It never alerts. `analyze-unity-perf` runs on demand | taste | `.cursor/skills/analyze-unity-perf/SKILL.md` |
| 8 | Perf steps run inside the smoke job, after smoke, on the same workspace and release builds, on schedule or dispatch only. A dispatch with `pr` set is forced to dry run | taste | `checkout` `clean: true` and the release job would clobber a separate job's `build/` |
| 9 | D7 line "nightly perf 14 min" (about 12 typical). The busy wait and builds are printed outside the budget. Over budget shortens the steady window | taste | D7 mechanism |
| 10 | The run is flagged busy on an exe-basename match (`pgrep -x` SS3D-Server/SS3D-Client/Unity/Unity.exe/SS3D.x86_64, minus the job's PIDs), a `unityci/editor` container, or load average above 1.0 after a 5 min wait. Load average, governor and kernel are recorded | low-confidence | `Tools/ci/editor_session.sh` (ss3d-dev editor on the box) |
| 11 | When D12 skips the nightly, perf skips too. The detector counts runs, not days | taste | D12 |
| 12 | Tier 1 uses the nightly release builds | SS3D | logging.md: telemetry lines are written by every player build |
| 13 | Calibration is an owner dispatch (`repeats=5`, flagged `calibration`) that refuses to start 02:00–06:00 UTC. It is a sanity check only | taste | workflow cron times |
| 14 | The `dry_run` input defaults to true off develop and writes nothing | taste | — |
| 15 | Map: classic-ministation, frozen at `Testing/performance/fixtures/perf-station.json`. `refresh-fixture` copies it and adds an epoch line. Drift is printed, with a warning after 30 days | SS3D + taste | `run_smoketest.sh:129` default map |
| 16 | 4 headless clients, fixed. 8 on 4 N100 cores would measure contention | taste | T3 8-client check stays at Playtest 1 |
| 17 | New `run_perftest.sh`, modelled on `run_loadtest.sh` and sourcing `Testing/multiplayer/lib`, with stagger 3 | taste | `run_loadtest.sh` (`--stagger 0` hits the connect NRE) |
| 18 | The harness writes `marks/embarked` and `marks/breach` (on `BreachOpened`); `wait_mark` polls every 0.5 s | adaptation | MPPM shared result folder `Temp/mppm-automation`; `AtmosAutomation.cs:57` |
| 19 | Timeline after `embarked`: steady 5.5 min (alerting, first window dropped), then `atmos_budget 30`, then `breach_hull` + `scatter_items 40`, then breach about 3.5 min (record-only) | taste / low-confidence | `breach-budget-host.txt` (a hole wakes the whole region) |
| 20 | `wander`: seeded WASD held 1–4 s, re-rolled when stuck, through a virtual `Keyboard` + `QueueStateEvent` + `IgnoreFocus` on `yield null`. No camera, raycast or gameplay seam | low-confidence | `ServerWalkingAutomation.cs:251`; `HumanoidController.cs:340,480` |
| 21 | Each client is given an item at embark. Every 20 s `interact_nearest` pauses wander, drops (`InteractInHand(held, held)`), waits 1 s, picks up (`InteractInHand(item, hands)`), emits `InteractStats`, and logs an Error below 80% | SS3D / low-confidence | `InteractionController.cs:771` |
| 22 | A server-side drive of client bodies is rejected. If the move hook fails, the outcome is owner question 3 | taste | — |
| 23 | Opcodes live in `Systems/Testing`, are reachable only under `-testscript`, and allocate nothing per frame. `profile_start` writes only under `Logs/perf-capture/` | SS3D | `AutomationSubSystem.cs:46`; `ProceduralPerfAutomation` precedent; TECH_DEBT 1.12 |
| 24 | `perf_inject` is server-only and clamped 0–50 ms per tick. The scenario always carries `__INJECT_MS__` (default 0), so the hash never changes | taste | `run_loadtest.sh` `__DURATION__` precedent |
| 25 | The D8 header names steady frame time, tick deficit and round trip; not cheaper because it needs real builds and minutes of steady state | SS3D | D8 |
| 26 | `perf_trend.py`: Python stdlib, structured JSON properties, never message regex | SS3D | `procedural_perf.py`, `Tools/ci/class_size.py`; logging.md Pitfalls (JSON sink) |
| 27 | `point.json` schema 1 (fields under [Phases](#tier-1-nightly-trend)). Epoch and scenario hash are computed at the run's own checkout | taste | — |
| 28 | Dropped: server fps (capped at 60), client fps/p95 (headless, contended), exceptions (owned by the error gate) | taste | Boot.unity `_frameRate: 60`; `run_loadtest.sh` error gate |
| 29 | Primary (alerting) metrics: steady server `p95Ms`, `tickDeficit`, `cpuPct`, and client `rttMs`. The rest are record-only. Shadow mode can only remove from the allowlist | taste | — |
| 30 | band = median₁₀ + max(3 × 1.4826 × MAD₁₀, f × median₁₀), over unflagged epoch points excluding the 2 newest. f starts at 0.25 and is re-set after shadow mode to max(0.10, 2 × MAD/median). An alert needs 2 consecutive points over the band, and `tickDeficit` also needs baseline + 5. Creep check: 3-run median vs the epoch's first-7 median, +35%. No alert before 7 points | low-confidence | `Testing/performance/README.md` (20% noise on a different setup) |
| 31 | Auto-epoch on a change of Unity version or scenario hash. The hash covers templates, fixture, client count and the `Assets/FishNet` tree sha. The kernel is recorded only | taste | FishNet is vendored, with no manifest entry |
| 32 | Every attempt writes a row: busy points are flagged, failed runs get a `failed` stub. 5 trailing rows with no usable point produce a warning, a TREND.md banner and a weekly line | taste | — |
| 33 | Functional failures write no point. After shadow mode they go to `nightly-failure` (the report job reads PLAYMODE, SMOKE and PERF) | adaptation | D9, rule 7; owner question 1 |
| 34 | The report job (ubuntu-latest, `contents`/`issues: write`) pushes history with rebase-retry 3×, in concurrency group `perf-history-writer`. Artifact `perf-point` kept 30 days, `perf-run` 7 days | taste | existing report job |
| 35 | `Tools/ci/perf_issue.sh` is modelled on `nightly_issue.sh`. The job stays green on a regression and prints a `::warning::` | taste | `nightly_issue.sh` |
| 36 | Tier 2 builds `BuildBothForPerf` (Development) through game-ci, with environment `unity_tests`, its own stash `~/.cache/ss3d/Library-perfdev`, and a disk check | low-confidence | smoke job game-ci step; owner question 2 |
| 37 | Tier 2 is a `perf-capture` job in weekly-graphical.yml that needs the pilot job, with `always()`, in group `ss3d-editor-library`. D7 line: "weekly perf capture 15 min" | taste | weekly-graphical.yml |
| 38 | Clients: 1 graphical (1600×900 windowed, isolated `XDG_CONFIG_HOME`, Medium, 60 fps cap, vsync off) and 3 headless. Tier 2 never writes a point | SS3D + taste | networking-session-testing Pitfalls (remote pilot clicks) |
| 39 | Capture: binary log, 256 MB cap, no deep profiling, `logFile` rotated every 5 s (about 300 frames). Segments: steady 25 s, atmos sample 30 s, breach 25 s after `wait_mark breach` | low-confidence | Profiler frame-count preference |
| 40 | `ExportFromCommandLine` loads the chunks and accumulates. Main thread only, stated in the header. Fallback: the internal frame count by reflection, as debt. The header says the numbers aren't comparable with the release trend | taste / low-confidence | 2026-07 effort Known gaps |
| 41 | Diff by marker per segment: top-30 entries and exits, self time changed ≥ max(30%, 0.2 ms) per frame, GC ≥ max(30%, 1 KB) per frame, at most 15 lines | taste | — |
| 42 | Python tests run with `python3 -I -B`. The job always runs and the step skips on path mismatch | SS3D | class-size.yml header |
| 43 | EditMode exporter test: 10 frames to two chunks, restores Profiler state, `Assert.Ignore` if a capture is loaded | low-confidence | rule 1 |
| 44 | No validate.sh step. `run_perftest.sh` runs by hand | taste | — |
| 45 | Tier 1 done needs the scratch-branch injection proof. The real history and label are never touched | taste | — |
| 46 | Out of scope: PR-labelled perf runs, Windows, release-vs-development comparison, live server logs, worker-thread profiler data, T3's 8-client check | taste | — |

## Phases

Tier 1 ships first, then shadow mode runs, then Tier 2. Each tier's blind work comes before its rig visit.

### Tier 1: nightly trend

**Blind.** One PR per todo, in this order: `trend-tool`, `opcodes`, `harness`, `ci-tier1` with `docs-tier1`. Validate `opcodes` with `Testing/ui/validate.sh --steps compile,editmode`.

`point.json` schema 1 has these fields:

- **Run:** `run_id`, `sha`, `date`, `epoch`, `build`, `unity`, `kernel`, `fishnet_tree`, `scenario_hash`.
- **Runner and flag:** `loadavg_before`, `busy_procs`, `flagged` (null, `busy`, `calibration`, `dry-run` or `failed`).
- **Measurements:** `phases.{steady,breach}`, each with:
  - `server`: `p95Ms`, `p95Spread`, `maxMs`, `hitches`, `tickDeficit`, `multiTickFrames`, `gc0PerMin`, `heapMb`, `cpuPct`, `rssMb`, `atmosTickMs`;
  - `clients`: medians of `rttMs`, `gcPerMin`, `heapMb`;
  - `interact`: `attempts`, `successes`.

TREND.md columns: date · sha · steady p95 ms · breach max-p95 ms · hitches s/b · tickDeficit s/b · server CPU% · verdict.

**Rig.**

1. `rig-tier1`. The first check is that `wander` moves a body in a `-nographics` client. If it doesn't, ask owner question 3 before going further.
2. `shadow`: wait for 10 unflagged points.
3. `proof`.

### Tier 2: weekly capture

**Blind:** `exporter`, then `ci-tier2`.

**Rig:** `rig-tier2`.

**Then** `docs-sync`.

## Done when

| Check | Lane | Tier | Todos |
|-------|------|------|-------|
| Parser, detector (bands, epochs, close rule, stubs), trend and diff pass on fixtures | blind | Python unit | trend-tool |
| Opcodes compile; the analyzer gate is clean | blind | compile + EditMode | opcodes |
| A hand `run_perftest.sh` on the runner: 4 clients wander and interact (≥ 80%), marks fire, `point.json` is written | rig | scenario (built players) | harness, rig-tier1 |
| A dry-run dispatch prints a verdict line and writes nothing | rig | CI dispatch | ci-tier1 |
| 10 unflagged scheduled points on `perf-history`; shadow mode exited with f and the allowlist set | rig | CI scheduled | shadow |
| Two `inject_ms=20` proof dispatches open the `perf-regression-test` issue; three clean dispatches close it; the real history is untouched | rig | CI dispatch | proof |
| The EditMode exporter test loads two chunks and exports all four sections | blind | EditMode | exporter |
| Two consecutive scheduled weeklies write server and client reports; the second posts a diff comment on the pinned issue | rig | CI scheduled | ci-tier2, rig-tier2 |
| Docs: D7/D9, AGENTS.md, networking-session-testing Tests, logging.md and the 2026-07 Deferred list updated | blind | docs-check | docs-tier1, docs-sync |

## Risks

1. **A virtual keyboard doesn't drive a body in a `-nographics` player.** That leaves Tier 1 measuring the server only. *Shows early:* the first `rig-tier1` hand run, where the client's position doesn't move.
2. **Runner noise swamps the signal.** Possible causes: thermal state, another editor on the box, the governor. Bands get so wide that nothing ever alerts, or so narrow that issues flap. *Shows early:* calibration MAD above 15% of the median on `p95Ms`, or more than half the shadow points flagged busy.
3. **The breach phase never settles on classic-ministation.** It stays record-only forever, and atmos regressions go unalerted. *Shows early:* `p95Spread` in the breach phase across shadow points.
4. **Profiler chunk rotation or batchmode `LoadProfile` doesn't behave.** Tier 2 then needs the reflection fallback, as debt. *Shows early:* the EditMode exporter test.
5. **Disk on the runner.** A third Library stash (`Library-perfdev`) plus `.raw` chunks could fill the disk. *Shows early:* the disk check before the build in the first `ci-tier2` dispatch.
