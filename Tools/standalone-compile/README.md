# Standalone compile check

Compiles the project's C# without a Unity Editor or a Unity licence. It runs one Roslyn compile per assembly
definition, in dependency order, against the reference assemblies of the exact Unity version in
`ProjectSettings/ProjectVersion.txt`. Use it where `Testing/ui/validate.sh` can't run (cloud agent sessions, CI
without the self-hosted runner, a laptop without the Editor open) to catch compile errors and analyzer-gate errors
before a push.

It checks:

- every assembly under `Assets/` and every package `Packages/packages-lock.json` pins, with each asmdef's
  references, `defineConstraints`, `versionDefines`, `precompiledReferences` and `allowUnsafeCode`;
- the SS3D analyzer gate (SS3D0001–0008) and FishNet's analyzers, as errors;
- Unity's source generators (`[UxmlElement]`, `[CreateProperty]`) and the packages' own (Coimbra);
- with `--player`, the Linux player compile: no `UNITY_EDITOR`, no editor-only assemblies, no test assemblies.
  That catches editor-only code reaching a build.

It does not run tests, FishNet IL weaving or Burst, and it doesn't import assets. Its define set approximates the
Editor's (Linux Standalone target, plus the project's Standalone scripting defines), so a rare `#if` on an
`ENABLE_*` define can differ from Unity's. Passing here is not a substitute for `validate.sh --steps compile,editmode`
where that can run.

## Setup (once per machine; about 2 GB in `~/.cache/ss3d-standalone-compile`)

1. Install the .NET 8 SDK if `dotnet` is missing:

   ```bash
   curl -sSL https://dot.net/v1/dotnet-install.sh | bash -s -- --channel 8.0
   ```

2. Fetch the Unity reference assemblies, built-in packages and source generators. This streams the 4.5 GB Linux
   editor download and keeps about 1.8 GB:

   ```bash
   Tools/standalone-compile/fetch_unity.sh
   ```

3. Fetch the registry and git packages the lock file pins:

   ```bash
   python3 -I -B Tools/standalone-compile/fetch_packages.py
   ```

Rerun steps 2–3 after a Unity upgrade or a `packages-lock.json` change. Each skips what it already has.

## Run

```bash
python3 -I -B Tools/standalone-compile/compile.py
```

```bash
python3 -I -B Tools/standalone-compile/compile.py --player
```

```bash
python3 -I -B Tools/standalone-compile/compile.py --only SS3D.Systems
```

Errors print as `path(line,col): error CODE: message`, and the exit code is nonzero on any error. The first run
compiles about 180 assemblies in about a minute. Package assemblies are cached by lock file and Unity version, so
later runs rebuild only the project's assemblies (20–60 s). `--only` compiles one assembly and what it needs. `--list`
prints the plan without compiling. The response files land in `~/.cache/ss3d-standalone-compile/obj/<mode>/`, which
helps when you need to see one assembly's exact references or defines.

## How it maps Unity's rules

- A `.cs` file belongs to the nearest enclosing `.asmdef` or `.asmref` folder. Folders ending in `~` or starting
  with `.` are skipped, as Unity skips them.
- Engine references are `Managed/UnityEngine/UnityEngine*.dll` and `UnityEditor*.dll` (the latter only for the
  editor compile), plus the .NET 4.8 API subset Unity passes (`FRAMEWORK_ASSEMBLIES`).
- Unity 6 core packages are referenced implicitly: uGUI and the test runner, plus nunit wherever the test runner is
  added (`IMPLICIT_REFERENCES`).
- Precompiled DLLs follow their `PluginImporter` `.meta`: platform compatibility, `isExplicitlyReferenced`, and
  `overrideReferences`/`precompiledReferences` on the asmdef. A `RoslynAnalyzer`-labelled DLL applies to its asmdef
  and its direct referrers, or to everything when it sits outside every asmdef. Style linters (Roslynator, StyleCop,
  Microsoft.Unity.Analyzers) are skipped.
- Package test assemblies compile only for packages under `testables` in `Packages/manifest.json`.

When Unity's behaviour and this script disagree, fix the script and say which Unity rule it follows.
