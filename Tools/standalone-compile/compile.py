#!/usr/bin/env python3
"""Compile the project's C# the way the Unity Editor would, without Unity: one Roslyn compile per assembly.

It reads every .asmdef in Assets/ and in the packages Packages/packages-lock.json pins, works out each assembly's
sources, references and defines, and compiles them in dependency order against the reference assemblies of the
Unity editor named in ProjectSettings/ProjectVersion.txt. Package assemblies are cached; project assemblies are
rebuilt every run. Errors print as `path(line,col): error CODE: message`, and the exit code is nonzero on any error.

It checks compile errors and the SS3D analyzer gate (SS3D0001-0008) only. It runs no tests, no IL weaving (FishNet
codegen) and no Burst, and its define set approximates the Editor's, so a rare `#if` branch can differ from Unity's.

Usage (after fetch_unity.sh and fetch_packages.py; see README.md):
  python3 -I -B Tools/standalone-compile/compile.py                # editor compile (UNITY_EDITOR, Editor assemblies)
  python3 -I -B Tools/standalone-compile/compile.py --player       # Linux player compile: no editor code
  python3 -I -B Tools/standalone-compile/compile.py --only SS3D.Systems
"""
import argparse
import concurrent.futures
import glob
import hashlib
import json
import os
import re
import shutil
import struct
import subprocess
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
CACHE = os.path.join(os.path.expanduser("~"), ".cache", "ss3d-standalone-compile")
GUID = re.compile(r"^guid:\s*([0-9a-f]{32})", re.M)


# ---------------------------------------------------------------- environment

def unity_version():
    text = open(os.path.join(ROOT, "ProjectSettings", "ProjectVersion.txt"), encoding="utf-8").read()
    return re.search(r"m_EditorVersion:\s*(\S+)", text).group(1)


def editor_data(cache):
    return os.path.join(cache, "unity", unity_version(), "Editor", "Data")


def find_dotnet():
    for candidate in (os.environ.get("DOTNET"), shutil.which("dotnet"), os.path.expanduser("~/.dotnet/dotnet")):
        if candidate and os.path.exists(candidate):
            return candidate
    sys.exit("dotnet not found: install the .NET 8 SDK (see README.md)")


def find_csc(dotnet):
    sdks = sorted(glob.glob(os.path.join(os.path.dirname(os.path.realpath(dotnet)), "sdk", "*", "Roslyn", "bincore", "csc.dll")))
    if not sdks:
        sys.exit("csc.dll not found under the .NET SDK")
    return sdks[-1]


def is_managed(path):
    """True when a PE file carries a CLR header (a .NET assembly, not a native plugin)."""
    try:
        with open(path, "rb") as f:
            data = f.read(4096)
        pe = struct.unpack_from("<I", data, 0x3C)[0]
        if data[pe:pe + 4] != b"PE\0\0":
            return False
        optional = pe + 24
        magic = struct.unpack_from("<H", data, optional)[0]
        directories = optional + (96 if magic == 0x10B else 112)
        rva, size = struct.unpack_from("<II", data, directories + 14 * 8)
        return size > 0
    except (OSError, struct.error):
        return False


# ---------------------------------------------------------------- defines

def unity_defines(version, player):
    major, minor, patch = re.match(r"(\d+)\.(\d+)\.(\d+)", version).groups()
    defines = [f"UNITY_{major}", f"UNITY_{major}_{minor}", f"UNITY_{major}_{minor}_{patch}"]
    for year in range(2017, 2024):
        for m in range(1, 5):
            defines.append(f"UNITY_{year}_{m}_OR_NEWER")
    for m in range(0, int(minor) + 1):
        defines.append(f"UNITY_{major}_{m}_OR_NEWER")
    defines += [
        "UNITY_64", "UNITY_STANDALONE_LINUX", "UNITY_STANDALONE", "PLATFORM_STANDALONE_LINUX", "PLATFORM_STANDALONE",
        "ENABLE_MONO", "NET_4_6", "NET_UNITY_4_8", "NET_STANDARD", "NET_STANDARD_2_0", "NET_STANDARD_2_1", "NET_LEGACY",
        "CSHARP_7_3_OR_NEWER", "CSHARP_7_OR_LATER", "UNITY_ASSERTIONS", "TRACE", "DEBUG", "DEVELOPMENT_BUILD",
        "UNITY_INCLUDE_TESTS", "ENABLE_INPUT_SYSTEM", "ENABLE_LEGACY_INPUT_MANAGER", "ENABLE_PHYSICS", "ENABLE_AUDIO",
        "ENABLE_UNITYWEBREQUEST", "ENABLE_CLOUD_SERVICES", "ENABLE_UNITY_COLLECTIONS_CHECKS", "ENABLE_BURST_AOT",
        "ENABLE_PROFILER", "ENABLE_UNITYEVENTS", "ENABLE_VR", "ENABLE_AR", "ENABLE_DIRECTOR", "ENABLE_TEXTURE_STREAMING",
        "ENABLE_MANAGED_JOBS", "ENABLE_MANAGED_TRANSFORM_JOBS", "ENABLE_MANAGED_ANIMATION_JOBS", "ENABLE_MANAGED_AUDIO_JOBS",
        "ENABLE_UNITY_GAME_SERVICES_ANALYTICS_SUPPORT", "UNITY_PRO_LICENSE", "TEXTCORE_FONT_ENGINE_1_5_OR_NEWER",
        "TEXTCORE_1_0_OR_NEWER", "ENABLE_RUNTIME_GI", "ENABLE_NAVIGATION_OFFMESHLINK_TO_NAVMESHLINK",
    ]
    if player:
        defines.remove("UNITY_INCLUDE_TESTS")  # a player build leaves test assemblies out
    else:
        defines += ["UNITY_EDITOR", "UNITY_EDITOR_64", "UNITY_EDITOR_LINUX"]
    settings = open(os.path.join(ROOT, "ProjectSettings", "ProjectSettings.asset"), encoding="utf-8").read()
    match = re.search(r"^\s+Standalone:\s*(\S*)\s*$", settings.split("scriptingDefineSymbols:", 1)[1], re.M)
    if match and match.group(1):
        defines += match.group(1).split(";")
    return defines


def version_tuple(text):
    parts = re.findall(r"\d+", text.split("-")[0])
    return tuple(int(p) for p in (parts + ["0", "0", "0"])[:3])


def in_range(version, expression):
    """Unity's versionDefines expression: '1.2' (>=), '[1.0,2.0)', '(,3.0]', and so on."""
    expression = expression.strip()
    if not expression:
        return True
    v = version_tuple(version)
    if expression[0] not in "[(":
        return v >= version_tuple(expression)
    low, _, high = expression[1:-1].partition(",")
    if "," not in expression:
        return v == version_tuple(low)
    ok = True
    if low.strip():
        ok &= v >= version_tuple(low) if expression[0] == "[" else v > version_tuple(low)
    if high.strip():
        ok &= v <= version_tuple(high) if expression[-1] == "]" else v < version_tuple(high)
    return ok


def constraint_met(constraint, defines):
    for alternative in constraint.split("||"):
        alternative = alternative.strip()
        if alternative.startswith("!"):
            if alternative[1:] not in defines:
                return True
        elif alternative in defines:
            return True
    return False


# ---------------------------------------------------------------- discovery

class Assembly:
    def __init__(self, path, data, package, is_project):
        self.path = path
        self.dir = os.path.dirname(path)
        self.data = data
        self.name = data["name"]
        self.package = package
        self.is_project = is_project
        self.sources = []
        self.extra_dirs = []

    @property
    def editor_only(self):
        include = self.data.get("includePlatforms") or []
        return include == ["Editor"]


def skipped_dir(name):
    return name.startswith(".") or name.endswith("~") or name in ("Library", "Temp", "obj")


def package_roots(cache, data):
    lock = json.load(open(os.path.join(ROOT, "Packages", "packages-lock.json"), encoding="utf-8"))["dependencies"]
    builtin = os.path.join(data, "Resources", "PackageManager", "BuiltInPackages")
    roots = {}
    for name, entry in lock.items():
        source = entry["source"]
        if source == "embedded":
            path = os.path.join(ROOT, "Packages", name)
        elif source == "builtin":
            path = os.path.join(builtin, name)
        else:
            path = os.path.join(cache, "packages", f"{name}@{entry.get('hash') or entry['version']}")
        if os.path.isdir(path):
            version = entry["version"]
            if source in ("builtin", "embedded", "git"):
                try:
                    version = json.load(open(os.path.join(path, "package.json"), encoding="utf-8"))["version"]
                except (OSError, KeyError, ValueError):
                    pass
            roots[name] = (path, version)
        elif source != "builtin" or not name.startswith("com.unity.modules."):
            print(f"warning: package {name} missing at {path}", file=sys.stderr)
    return roots


def walk(root):
    for dirpath, dirnames, filenames in os.walk(root):
        dirnames[:] = sorted(d for d in dirnames if not skipped_dir(d))
        yield dirpath, filenames


def discover(cache, data):
    roots = package_roots(cache, data)
    trees = [(os.path.join(ROOT, "Assets"), None, True)] + [(path, name, False) for name, (path, _) in roots.items()]
    assemblies, by_guid, asmrefs, plugins = {}, {}, [], []
    for tree, package, is_project in trees:
        for dirpath, filenames in walk(tree):
            for filename in filenames:
                full = os.path.join(dirpath, filename)
                if filename.endswith(".asmdef"):
                    try:
                        content = json.load(open(full, encoding="utf-8-sig"))
                    except ValueError as error:
                        print(f"warning: unreadable {full}: {error}", file=sys.stderr)
                        continue
                    assembly = Assembly(full, content, package, is_project)
                    assemblies[assembly.name] = assembly
                    meta = full + ".meta"
                    if os.path.exists(meta):
                        found = GUID.search(open(meta, encoding="utf-8").read())
                        if found:
                            by_guid[found.group(1)] = assembly.name
                elif filename.endswith(".asmref"):
                    asmrefs.append(full)
                elif filename.lower().endswith(".dll"):
                    plugins.append((full, is_project))
    for path in asmrefs:
        reference = json.load(open(path, encoding="utf-8-sig")).get("reference", "")
        target = by_guid.get(reference[5:]) if reference.startswith("GUID:") else reference
        if target in assemblies:
            assemblies[target].extra_dirs.append(os.path.dirname(path))
    # Each .cs belongs to the nearest enclosing .asmdef/.asmref folder.
    owners = {a.dir: a.name for a in assemblies.values()}
    for a in assemblies.values():
        for extra in a.extra_dirs:
            owners[extra] = a.name
    loose = []
    for tree, _, is_project in trees:
        for dirpath, filenames in walk(tree):
            cs = [f for f in filenames if f.endswith(".cs")]
            if not cs:
                continue
            owner, probe = None, dirpath
            while True:
                if probe in owners:
                    owner = owners[probe]
                    break
                if probe == tree or len(probe) <= len(ROOT):
                    break
                probe = os.path.dirname(probe)
            if owner:
                assemblies[owner].sources += [os.path.join(dirpath, f) for f in cs]
            elif is_project:
                loose += [os.path.join(dirpath, f) for f in cs]
    return assemblies, by_guid, plugins, roots, loose


def plugin_platforms(text):
    """{platform: enabled} and the Any block's exclusions from a PluginImporter .meta (old and new layouts)."""
    enabled, excludes = {}, {}
    # New layout: "    Any:\n      enabled: 1\n      settings:\n        Exclude Editor: 0"
    for match in re.finditer(r"^    (\w[\w ]*):\s*\n      enabled:\s*(\d)((?:\n {6,}.*)*)", text, re.M):
        enabled[match.group(1)] = match.group(2) == "1"
        if match.group(1) == "Any":
            excludes.update((k, v == "1") for k, v in re.findall(r"Exclude (\w+):\s*(\d)", match.group(3)))
    # Old layout: "  - first:\n      Editor: Editor\n    second:\n      enabled: 1"
    for match in re.finditer(r"- first:\s*\n\s+([^\n:]*):\s*([^\n]*)\n\s+second:\s*\n\s+enabled:\s*(\d)((?:\n {6,}.*)*)", text):
        group, name = match.group(1).strip(" '"), match.group(2).strip(" '")
        key = "Any" if group in ("Any", "") and name in ("Any", "") else name
        enabled[key] = match.group(3) == "1"
        if key == "Any":
            excludes.update((k, v == "1") for k, v in re.findall(r"Exclude (\w+):\s*(\d)", match.group(4)))
    return enabled, excludes


def plugin_info(path):
    """(managed, explicit, editor_ok, player_ok, analyzer) from a plugin's .meta."""
    meta = path + ".meta"
    text = open(meta, encoding="utf-8").read() if os.path.exists(meta) else ""
    analyzer = "RoslynAnalyzer" in text
    explicit = re.search(r"isExplicitlyReferenced:\s*1", text) is not None
    if not text:
        return is_managed(path), explicit, True, True, analyzer
    enabled, excludes = plugin_platforms(text)
    any_on = enabled.get("Any", False)
    editor_ok = enabled.get("Editor", False) or (any_on and not excludes.get("Editor", False))
    player_ok = enabled.get("Linux64", False) or (any_on and not excludes.get("Linux64", False))
    return is_managed(path), explicit, editor_ok, player_ok, analyzer


# ---------------------------------------------------------------- planning

def is_test_assembly(data):
    """A package test assembly: Unity compiles these only for packages listed under testables."""
    if "TestAssemblies" in (data.get("optionalUnityReferences") or []):
        return True
    return False


# Unity 6 core packages whose assemblies every assembly sees without naming them; the editor ones only from
# editor-only assemblies.
IMPLICIT_REFERENCES = ("UnityEngine.UI", "UnityEngine.TestRunner")
IMPLICIT_EDITOR_REFERENCES = ("UnityEditor.UI", "UnityEditor.TestRunner")
LINT_ANALYZERS = ("Roslynator", "StyleCop", "Microsoft.Unity.Analyzers")


def depends_closure(included, name):
    """Every assembly name `name` references directly or indirectly, by its asmdef references only."""
    seen, stack = set(), [name]
    while stack:
        current = stack.pop()
        for reference in getattr(included[current], "raw_refs", []):
            if reference in included and reference not in seen:
                seen.add(reference)
                stack.append(reference)
    return seen


def plan(assemblies, by_guid, roots, defines, player, testables):
    """Assemblies to compile, in dependency order, with resolved references and defines."""
    def resolve(reference):
        return by_guid.get(reference[5:]) if reference.startswith("GUID:") else reference

    included = {}
    for a in assemblies.values():
        data = a.data
        include, exclude = data.get("includePlatforms") or [], data.get("excludePlatforms") or []
        platform = "LinuxStandalone64" if player else "Editor"
        if include and platform not in include:
            continue
        if platform in exclude:
            continue
        local = set(defines)
        if player and is_test_assembly(data):
            continue
        if not a.is_project and a.package not in testables:
            local.discard("UNITY_INCLUDE_TESTS")
        for vd in data.get("versionDefines") or []:
            resource = vd.get("name", "")
            if resource == "Unity":
                version = unity_version()
            elif resource in roots:
                version = roots[resource][1]
            else:
                continue
            if in_range(version, vd.get("expression", "")):
                local.add(vd["define"])
        if not all(constraint_met(c, local) for c in data.get("defineConstraints") or []):
            continue
        if not a.is_project and a.package not in testables and is_test_assembly(data):
            continue
        if not a.sources:
            continue
        a.defines = sorted(local)
        included[a.name] = a
    for a in included.values():
        a.raw_refs = [resolve(r) for r in a.data.get("references") or []]
    for a in included.values():
        a.refs = []
        for name in a.raw_refs:
            if name in included and name != a.name:
                a.refs.append(name)
        # Unity 6 references the built-in uGUI assemblies from every assembly that takes engine references.
        a.extra_precompiled = set()
        if not a.data.get("noEngineReferences") and a.name not in IMPLICIT_REFERENCES + IMPLICIT_EDITOR_REFERENCES:
            implicit = IMPLICIT_REFERENCES + (IMPLICIT_EDITOR_REFERENCES if a.editor_only else ())
            for name in implicit:
                if name in included and name != a.name and name not in a.refs and a.name not in depends_closure(included, name):
                    a.refs.append(name)
                    if "TestRunner" in name:
                        a.extra_precompiled.add("nunit.framework.dll")
        if "TestAssemblies" in (a.data.get("optionalUnityReferences") or []):
            for name in ("UnityEngine.TestRunner", "UnityEditor.TestRunner"):
                if name in included and name not in a.refs and name != a.name:
                    a.refs.append(name)
    # Assembly-CSharp style auto references are not used here: every project folder sits under an asmdef.
    order, state = [], {}

    def visit(name, stack):
        if state.get(name) == 2:
            return
        if state.get(name) == 1:
            print(f"warning: reference cycle {' -> '.join(stack + [name])}", file=sys.stderr)
            return
        state[name] = 1
        for dep in included[name].refs:
            visit(dep, stack + [name])
        state[name] = 2
        order.append(name)

    for name in sorted(included):
        visit(name, [])
    return [included[n] for n in order]


# ---------------------------------------------------------------- compiling

FRAMEWORK_ASSEMBLIES = (
    "mscorlib", "System", "System.Core", "System.Runtime.Serialization", "System.Xml", "System.Xml.Linq",
    "System.Numerics", "System.Numerics.Vectors", "System.Net.Http", "System.IO.Compression", "Microsoft.CSharp",
    "System.Data", "System.Drawing", "System.ComponentModel.Composition", "System.Transactions",
    "System.Runtime.CompilerServices.Unsafe",
)


def framework_references(data, player):
    api = os.path.join(data, "UnityReferenceAssemblies", "unity-4.8-api")
    # The .NET 4.8 assemblies Unity passes to every compile (not all of unity-4.8-api: Accessibility.dll's
    # top-level namespace, for one, would shadow types named Accessibility).
    refs = [os.path.join(api, n + ".dll") for n in FRAMEWORK_ASSEMBLIES]
    # The Editor compiles against the .NET Framework 4.8 API; its Facades include a netstandard.dll of forwards.
    refs += glob.glob(os.path.join(api, "Facades", "*.dll"))
    managed = os.path.join(data, "Managed", "UnityEngine")
    for dll in sorted(glob.glob(os.path.join(managed, "*.dll"))):
        base = os.path.basename(dll)
        if not base.startswith(("UnityEngine", "UnityEditor")):
            continue  # Unity.Cecil and friends clash with the Mono.Cecil package
        if player and base.startswith("UnityEditor"):
            continue
        refs.append(dll)
    if not player:
        refs += [os.path.join(data, "Managed", "UnityEditor.Graphs.dll")]
    # Unique by file name: a later duplicate would make csc report CS1703.
    seen, unique = set(), []
    for r in refs:
        key = os.path.basename(r).lower()
        if key not in seen and os.path.exists(r):
            seen.add(key)
            unique.append(r)
    return unique


def compile_one(job):
    a, rsp_path, out_path, dotnet, csc = job
    result = subprocess.run([dotnet, csc, f"@{rsp_path}"], capture_output=True, text=True)
    return a.name, result.returncode, result.stdout + result.stderr, out_path


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--cache", default=CACHE)
    parser.add_argument("--player", action="store_true", help="compile for the Linux player: no UNITY_EDITOR, no editor assemblies")
    parser.add_argument("--only", action="append", default=[], help="stop after these assemblies (and what they need)")
    parser.add_argument("--jobs", type=int, default=os.cpu_count() or 4)
    parser.add_argument("--no-analyzers", action="store_true", help="skip the SS3D and FishNet analyzers")
    parser.add_argument("--list", action="store_true", help="print the assemblies and their sizes, compile nothing")
    args = parser.parse_args(argv)

    data = editor_data(args.cache)
    if not os.path.isdir(os.path.join(data, "Managed")):
        sys.exit(f"Unity reference assemblies not found at {data}: run Tools/standalone-compile/fetch_unity.sh")
    dotnet = find_dotnet()
    csc = find_csc(dotnet)
    manifest = json.load(open(os.path.join(ROOT, "Packages", "manifest.json"), encoding="utf-8"))
    testables = set(manifest.get("testables") or [])

    defines = set(unity_defines(unity_version(), args.player))
    assemblies, by_guid, plugins, roots, loose = discover(args.cache, data)
    ordered = plan(assemblies, by_guid, roots, defines, args.player, testables)
    if loose:
        print(f"note: {len(loose)} project .cs files sit under no asmdef and are not compiled (first: {os.path.relpath(loose[0], ROOT)})", file=sys.stderr)

    if args.only:
        wanted, stack = set(), list(args.only)
        by_name = {a.name: a for a in ordered}
        while stack:
            name = stack.pop()
            if name in by_name and name not in wanted:
                wanted.add(name)
                stack += by_name[name].refs
        ordered = [a for a in ordered if a.name in wanted]

    if args.list:
        for a in ordered:
            print(f"{a.name:60} {len(a.sources):5} files  {'project' if a.is_project else a.package}")
        return 0

    framework = framework_references(data, args.player)
    managed_plugins, analyzers = [], []
    owner_dirs = sorted(((a.dir, a.name) for a in assemblies.values()), key=lambda d: -len(d[0]))
    for path, is_project in plugins:
        managed, explicit, editor_ok, player_ok, analyzer = plugin_info(path)
        if analyzer:
            if os.path.basename(path).startswith(LINT_ANALYZERS):
                continue  # style linters: warnings only, and slow
            # An analyzer inside an asmdef folder applies to that assembly and its direct referrers; one outside
            # every asmdef applies to all assemblies.
            owner = next((name for d, name in owner_dirs if path.startswith(d + os.sep)), None)
            analyzers.append((path, owner))
            continue
        if not managed or not (player_ok if args.player else editor_ok):
            continue
        managed_plugins.append((path, explicit))
    if args.no_analyzers:
        analyzers = [(p, o) for p, o in analyzers if o is not None]  # keep source generators packages need
    generators = sorted(glob.glob(os.path.join(data, "Tools", "BuildPipeline", "Unity.SourceGenerators", "*.dll")))

    mode = "player" if args.player else "editor"
    out_dir = os.path.join(args.cache, "out", mode)
    obj_dir = os.path.join(args.cache, "obj", mode)
    os.makedirs(out_dir, exist_ok=True)
    os.makedirs(obj_dir, exist_ok=True)
    package_key = hashlib.sha1(open(os.path.join(ROOT, "Packages", "packages-lock.json"), "rb").read()
                               + unity_version().encode() + mode.encode()).hexdigest()[:12]

    built, failed = set(), {}
    pending = list(ordered)
    running = {}

    def schedule(pool, a):
        """Start (or skip) one assembly whose references are settled. True when it finished at once."""
        pending.remove(a)
        blocked = [r for r in a.refs if r in failed]
        if blocked:
            failed[a.name] = f"skipped: needs {', '.join(blocked)}"
            return True
        out_path = os.path.join(out_dir, a.name + ".dll")
        stamp = out_path + ".stamp"
        if not a.is_project and os.path.exists(out_path) and os.path.exists(stamp) \
                and open(stamp).read() == package_key:
            built.add(a.name)
            return True
        refs = [] if a.data.get("noEngineReferences") else list(framework)
        if a.data.get("noEngineReferences"):
            refs = [r for r in framework if not os.path.basename(r).startswith(("UnityEngine", "UnityEditor"))]
        refs += [os.path.join(out_dir, r + ".dll") for r in a.refs]
        if a.name.lower().endswith(".codegen") and not args.player:
            # Unity gives ILPostProcessor assemblies (*.CodeGen) the compilation pipeline API.
            refs.append(os.path.join(data, "Managed", "Unity.CompilationPipeline.Common.dll"))
        override = a.data.get("overrideReferences", False)
        wanted_pre = set(a.data.get("precompiledReferences") or []) | a.extra_precompiled
        for path, explicit in managed_plugins:
            base = os.path.basename(path)
            if base in wanted_pre or (not override and not explicit):
                refs.append(path)
        seen, unique_refs = set(), []
        for r in refs:
            key = os.path.basename(r).lower()
            if key not in seen:
                seen.add(key)
                unique_refs.append(r)
        lines = [
            "-nologo", "-target:library", "-langversion:9.0", "-deterministic", "-debug-", "-optimize-",
            "-nostdlib+", "-noconfig", "-nowarn:0169,0649,0414,1701,1702,0618,0612,8019,8632,8669,1591",
            "-warnaserror-", f"-out:{out_path}", f"-define:{';'.join(a.defines)}",
        ]
        if a.data.get("allowUnsafeCode"):
            lines.append("-unsafe")
        rsp_extra = os.path.join(a.dir, "csc.rsp")
        if os.path.exists(rsp_extra):
            lines += open(rsp_extra, encoding="utf-8").read().split()
        lines += [f'-r:"{r}"' for r in unique_refs]
        for path, owner in analyzers:
            if owner is None or owner == a.name or owner in a.refs:
                lines.append(f'-analyzer:"{path}"')
        lines += [f'-analyzer:"{p}"' for p in generators]
        lines += [f'"{source}"' for source in sorted(a.sources)]
        rsp_path = os.path.join(obj_dir, a.name + ".rsp")
        with open(rsp_path, "w", encoding="utf-8") as f:
            f.write("\n".join(lines) + "\n")
        running[pool.submit(compile_one, (a, rsp_path, out_path, dotnet, csc))] = a
        return False

    with concurrent.futures.ThreadPoolExecutor(max_workers=args.jobs) as pool:
        while pending or running:
            progressed = True
            while progressed:
                progressed = False
                for a in [a for a in pending if all(r in built or r in failed for r in a.refs)]:
                    progressed |= schedule(pool, a)
            if not running:
                for a in pending:
                    failed[a.name] = "skipped: unresolved references"
                pending.clear()
                break
            done, _ = concurrent.futures.wait(running, return_when=concurrent.futures.FIRST_COMPLETED)
            for future in done:
                a = running.pop(future)
                name, code, output, out_path = future.result()
                errors = [l for l in output.splitlines() if ": error " in l]
                if code == 0:
                    built.add(name)
                    if not a.is_project:
                        open(out_path + ".stamp", "w").write(package_key)
                    print(f"ok    {name}", flush=True)
                else:
                    failed[name] = f"{len(errors)} errors"
                    print(f"FAIL  {name} ({len(errors)} errors)", flush=True)
                    for line in (errors or output.splitlines())[:200]:
                        print("  " + line.replace(ROOT + os.sep, ""), flush=True)

    project_failed = [n for n in failed if assemblies[n].is_project]
    package_failed = [n for n in failed if not assemblies[n].is_project]
    print()
    print(f"{len(built)} assemblies compiled, {len(failed)} failed or skipped "
          f"({len(project_failed)} project, {len(package_failed)} package).")
    for name in sorted(failed):
        print(f"  {name}: {failed[name]}")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
