#!/bin/bash
# Builds Luaground.dll against the game's own libraries.  Usage: build.sh <output folder> [extra .cs files]
# ONLY="Fx.cs Sound.cs" build.sh ...  compiles just Sandbox.cs, Host.cs and the named files (give stand-ins for the rest as extra files)
set -e
M="C:/Program Files (x86)/Steam/steamapps/common/People Playground/People Playground_Data/Managed"
HERE="$(cd "$(dirname "$0")" && pwd)"; OUT="$1"; shift; mkdir -p "$OUT"
CSC=$(ls -d "/c/Program Files/dotnet/sdk/"*/Roslyn/bincore/csc.dll | tail -1)
REFS=(); for f in mscorlib netstandard System System.Core Assembly-CSharp Assembly-CSharp-firstpass Newtonsoft.Json Unity.TextMeshPro UnityEngine.UI \
  UnityEngine UnityEngine.CoreModule UnityEngine.Physics2DModule UnityEngine.AudioModule UnityEngine.ParticleSystemModule UnityEngine.ImageConversionModule \
  UnityEngine.InputLegacyModule UnityEngine.TextRenderingModule UnityEngine.UIModule UnityEngine.AnimationModule UnityEngine.UnityWebRequestModule UnityEngine.UnityWebRequestAudioModule; do REFS+=("-r:$M/$f.dll"); done
SRC=(); for f in "$HERE"/src/*.cs; do b=$(basename "$f"); if [ -z "$ONLY" ] || [[ " Sandbox.cs Host.cs $ONLY " == *" $b "* ]]; then SRC+=("$(cygpath -w "$f")"); fi; done
timeout 50 dotnet "$(cygpath -w "$CSC")" -nologo -noconfig -nostdlib -langversion:7.3 -target:library -optimize+ -warn:4 -nowarn:1701,1702,0618 -deterministic -out:"$(cygpath -w "$OUT")\\Luaground.dll" "${REFS[@]}" "${SRC[@]}" "$@" < /dev/null
