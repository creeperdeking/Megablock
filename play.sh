#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")"

godot_win='C:\Program Files (x86)\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe'
dotnet_win='C:\Program Files\dotnet\dotnet.exe'

if command -v cygpath >/dev/null 2>&1; then
  project="$(cygpath -w "$PWD")"
  godot="$(cygpath -u "$godot_win")"
  dotnet="$(cygpath -u "$dotnet_win")"
elif command -v wslpath >/dev/null 2>&1; then
  project="$(wslpath -w "$PWD")"
  godot="$(wslpath -u "$godot_win")"
  dotnet="$(wslpath -u "$dotnet_win")"
else
  project="$PWD"
  godot="$godot_win"
  dotnet="$dotnet_win"
fi

# Build with the .NET SDK. Launching Godot's editor with --build-solutions
# loads the editor layout and can leave the console wrapper waiting forever.
"$dotnet" build "$project\\Megablock.csproj" --nologo
"$godot" --path "$project"
