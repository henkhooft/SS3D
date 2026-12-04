# Agent guide — SS3D

SS3D is a Unity 6 / URP multiplayer game on FishNet; gameplay code lives under `Assets/Scripts/SS3D/`. This file holds the **tripwires**: mistakes that are frequent, costly or silent. [Documents/SKILL.md](Documents/SKILL.md) is canonical for everything you write under `Documents/` (layers, headers, templates, linking); read it first.

## Session start: check the last nightly

Run `gh issue list --label nightly-failure --state open` (and `--label weekly-failure` before UI or session work). An open issue means develop is already red: read it before blaming your change for a failure it lists, and add nothing to a tier that is over its budget ([testing philosophy](Documents/architecture/2026-11_testing-philosophy.md#harness-contracts) D7, D9).

## Navigate docs before searching code

1. Find the domain in [Documents/architecture/INDEX.md](Documents/architecture/INDEX.md). For **what to build next** or **what blocks a playable goal**, start at [Documents/milestones/INDEX.md](Documents/milestones/INDEX.md).
2. Open its **system map** under `Documents/architecture/systems/` for entry points and key files.
3. Before UI Toolkit, FishNet or prefab work, read the map's **Pitfalls**: failures that compile and run but misbehave silently.
4. Then read the specific files or run a targeted search. Search wider when the map is a `stub`, the task crosses domains no map covers, or you are checking a map's accuracy.

A map whose `Verified` stamp is far behind `HEAD` may be stale: confirm its **Start here** files before relying on it. Fix a wrong map with `update-system-docs`. `Documents/archive/` (hidden from default search) holds shipped efforts and completed plans; open one only for the *why* behind a choice.

## Art and icons

- Art: [art-asset-index.md](Documents/art-asset-index.md) maps [RE-SS3D/SS3D-Art](https://github.com/RE-SS3D/SS3D-Art) sources to `Assets/Art/` paths; `art-available-for-import.json` lists what isn't imported yet. Rerun `python3 Tools/generate_art_index.py` after importing.
- Icons: search [icon-index.md](Documents/icon-index.md) / `icon-index.json`; rerun `python3 Tools/generate_icon_index.py` after adding one. Every icon image (SVG/PNG) goes under `Assets/Art/Icons/`. An icon *catalog* ScriptableObject may sit beside its system, in a folder named differently from the image folder ([asset taxonomy](Documents/architecture/2026-07_asset-file-structure-taxonomy.md)).

## Gameplay: fit an SS13 game

- **SS13 is the yardstick.** Gameplay you add or change must fit a game built on Space Station 13: it serves a [vision](Documents/design/vision.md) pillar (§2), reads as clearly as the 2D original (§3), and matches the [expected-content catalog](Documents/milestones/expected-content.md), where /tg/station is the default spec and SS14 supplies numbers. Design docs are a guide and often incomplete: where one is silent or disagrees with SS13, follow SS13 and fix the doc.
- **Design docs change with the gameplay.** A PR that decides or changes gameplay updates the domain's `Documents/design/` doc in the same delivery (WHAT/WHY only, citing the /tg/ or catalog precedent) and lists each design change in its description. A deliberate departure from SS13, such as a 3D need or a scope cut, goes into the doc with its reason. The independent review gives every design change a verdict. `vision.md` and the catalog's **Gate** column stay the owner's.
- **Plans, system maps and milestones are yours too.** After feature work, run the **`update-system-docs`** skill: maps (`Verified` stamp, new Pitfalls), INDEX, plans and efforts (archive what shipped), milestone slices and focus.

## Versioning and testing

- **Versioning:** a change that breaks old saves bumps `PersistenceEnvelope.CurrentSchemaVersion`; one that breaks old clients ends its commit message with `Protocol-Bump: yes` (the protocol number itself is never hand-edited); a commit that completes a player-visible feature ends with `Version-Bump: minor`. MAJOR is a team decision ([game versioning](Documents/architecture/2026-10_game-versioning.md)).
- **Testing:** run `Testing/ui/validate.sh --steps compile,editmode` plus the focused steps for the systems you touched, and `visual` (reading its screenshots) only for visual changes. `--nightly` and `--weekly` are for the owner to ask for; they take ~25 min and run on the self-hosted runner. Tiers: [testing philosophy](Documents/architecture/2026-11_testing-philosophy.md); runbook: [Testing/ui/README.md](Testing/ui/README.md).

## Composition, prefabs and UI

Before adding a SubSystem, entity behaviour or UI surface, read [agent-first composition](Documents/architecture/2026-07_agent-first-composition.md).

- Register systems and UI hosts without editing `Boot.unity` / `Game.unity`, unless the task *is* the bootstrap effort.
- Change mega-prefabs (above all `Human.prefab`) through a **tier-B PrefabUtility recipe** (static `SetupAll`/`Wire`, registered on the domain's **Run All …** aggregator), or wait for the owning redesign's Phase 0 rewire. One-shot wiring gets no permanent `SS3D/.../Setup …` MenuItem ([editor tooling tiers](Documents/architecture/2026-07_editor-tooling-tiers.md)).
- New UI is UI Toolkit (UXML/USS) with the catalog/path pattern: interim reference [machine-interface](Documents/architecture/systems/machine-interface.md), target shell [ui-shell](Documents/architecture/systems/ui-shell.md). Extend `UiCatalogBuilderKit` / the umbrella rebuild rather than adding a per-surface `Rebuild Asset Catalog` MenuItem.
- uGUI/TMP is condemned: replace it, never extend or bridge-migrate it. Analyzer rule SS3D0004 enforces this outside the ten grandfathered views; keep those views from growing, and fix rather than suppress ([analyzer gate](Documents/architecture/systems/analyzer-gate.md)).
- A system map marked **condemned** is replaced per its linked design doc with a Phase 0 purge, not fixed or extended.
