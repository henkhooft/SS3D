#!/usr/bin/env bash
# Download the Unity editor that ProjectSettings/ProjectVersion.txt names and keep only what compiling needs:
# the engine/editor reference assemblies, the .NET API surface, built-in packages and Unity's source generators.
# No Unity licence is involved: nothing here runs the Editor. About 4.5 GB is streamed; ~2 GB is kept.
# Usage: Tools/standalone-compile/fetch_unity.sh [cache dir]
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/../.."
cache="${1:-$HOME/.cache/ss3d-standalone-compile}"
version=$(sed -n 's/^m_EditorVersionWithRevision: \([^ ]*\) (\([0-9a-f]*\)).*/\1/p' ProjectSettings/ProjectVersion.txt)
revision=$(sed -n 's/^m_EditorVersionWithRevision: \([^ ]*\) (\([0-9a-f]*\)).*/\2/p' ProjectSettings/ProjectVersion.txt)
dest="$cache/unity/$version"
if [ -f "$dest/.complete" ]; then
  echo "Unity $version reference files already in $dest"
  exit 0
fi
url="https://download.unity3d.com/download_unity/$revision/LinuxEditorInstaller/Unity-$version.tar.xz"
echo "Streaming $url"
rm -rf "$dest" && mkdir -p "$dest"
curl -fsSL "$url" | xz -d -T0 | tar -x -C "$dest" --wildcards \
  'Editor/Data/Managed/*' \
  'Editor/Data/NetStandard/*' \
  'Editor/Data/UnityReferenceAssemblies/*' \
  'Editor/Data/Resources/PackageManager/BuiltInPackages/*' \
  'Editor/Data/Tools/BuildPipeline/Unity.SourceGenerators/*'
touch "$dest/.complete"
echo "Unity $version reference files in $dest"
