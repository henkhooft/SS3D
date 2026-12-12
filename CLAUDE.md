# CLAUDE.md

@AGENTS.md

## Claude Code specifics

- **Repo history:** active branch is `develop` on [RE-SS3D/SS3D](https://github.com/RE-SS3D/SS3D). Commits from before the November 2026 merge refer to the old fork's PRs and issues as `#N`; look those up as `henkhooft/SS3D#N`.
- **Unity Editor:** Unity `6000.3.28f1`. With the Editor open, validate through `Testing/ui/validate.sh`. For a batchmode client/server build, close the Editor and run `Tools/build_client_and_server.sh` (`UNITY_EDITOR_PATH` picks the Unity executable).
- **Skills:** project skills are in `.claude/skills/`. Unity perf, Frame Debugger and multiplayer-smoke skills are in `.cursor/skills/`; read their `SKILL.md` when a task calls for them.
