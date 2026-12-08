#!/usr/bin/env python3
"""Fetch the registry and git packages that Packages/packages-lock.json pins, into a cache folder.

Built-in packages come from the Unity editor download (see fetch_unity.sh); embedded ones are already in Packages/.
Usage: python3 -I -B Tools/standalone-compile/fetch_packages.py [--cache DIR]
"""
import argparse
import io
import json
import os
import shutil
import subprocess
import sys
import tarfile
import urllib.request

ROOT = os.path.dirname(os.path.dirname(os.path.dirname(os.path.abspath(__file__))))
DEFAULT_CACHE = os.path.join(os.path.expanduser("~"), ".cache", "ss3d-standalone-compile")


def fetch_json(url):
    with urllib.request.urlopen(url, timeout=60) as response:
        return json.load(response)


def fetch_registry(name, version, registry, dest):
    meta = fetch_json(f"{registry.rstrip('/')}/{name}")
    tarball = meta["versions"][version]["dist"]["tarball"]
    with urllib.request.urlopen(tarball, timeout=300) as response:
        data = response.read()
    tmp = dest + ".tmp"
    shutil.rmtree(tmp, ignore_errors=True)
    os.makedirs(tmp)
    with tarfile.open(fileobj=io.BytesIO(data), mode="r:gz") as archive:
        archive.extractall(tmp, filter="data")
    inner = os.path.join(tmp, "package")
    os.replace(inner if os.path.isdir(inner) else tmp, dest)
    shutil.rmtree(tmp, ignore_errors=True)


def fetch_git(spec, commit, dest):
    url, _, path = spec.split("#")[0].partition("?path=")
    clone = dest + ".clone"
    shutil.rmtree(clone, ignore_errors=True)
    subprocess.run(["git", "init", "-q", clone], check=True)
    subprocess.run(["git", "-C", clone, "fetch", "-q", "--depth", "1", url, commit], check=True)
    subprocess.run(["git", "-C", clone, "checkout", "-q", "FETCH_HEAD"], check=True)
    os.replace(os.path.join(clone, path.strip("/")), dest)
    shutil.rmtree(clone, ignore_errors=True)


def main(argv=None):
    parser = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    parser.add_argument("--cache", default=DEFAULT_CACHE)
    args = parser.parse_args(argv)
    lock = json.load(open(os.path.join(ROOT, "Packages", "packages-lock.json"), encoding="utf-8"))["dependencies"]
    packages = os.path.join(args.cache, "packages")
    os.makedirs(packages, exist_ok=True)
    for name, entry in sorted(lock.items()):
        source = entry["source"]
        if source not in ("registry", "git"):
            continue
        key = entry.get("hash") or entry["version"]
        dest = os.path.join(packages, f"{name}@{key}")
        if os.path.isdir(dest):
            continue
        print(f"fetch {name} {key}", flush=True)
        if source == "registry":
            fetch_registry(name, entry["version"], entry["url"], dest)
        else:
            fetch_git(entry["version"], entry["hash"], dest)
    return 0


if __name__ == "__main__":
    sys.exit(main())
