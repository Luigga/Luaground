#!/bin/bash
# Builds the installer around a finished Luaground.dll.  Usage: installer/build.sh <Luaground.dll> <output folder>
set -e
HERE="$(cd "$(dirname "$0")" && pwd)"; DLL="$(cygpath -aw "$1")"; mkdir -p "$2"; OUT="$(cygpath -aw "$2")"
F="C:/Windows/Microsoft.NET/Framework64/v4.0.30319"
CSC=$(ls -d "/c/Program Files/dotnet/sdk/"*/Roslyn/bincore/csc.dll | tail -1)
REFS=(); for f in mscorlib System System.Core System.Xml System.Web.Extensions System.Xaml WPF/PresentationFramework WPF/PresentationCore WPF/WindowsBase; do REFS+=("-r:$F/$f.dll"); done
cd "$HERE"
RES=(); for f in Window.xaml scene.png logo.png stand.png float.png icon.ico; do RES+=("-resource:$f,$f"); done
timeout 50 dotnet "$(cygpath -w "$CSC")" -nologo -noconfig -nostdlib -langversion:7.3 -target:winexe -platform:anycpu -optimize+ -warn:4 -deterministic \
  -win32icon:icon.ico -win32manifest:app.manifest -resource:"$DLL",Luaground.dll "${RES[@]}" -out:"$OUT\\LuagroundInstaller.exe" "${REFS[@]}" Installer.cs < /dev/null
