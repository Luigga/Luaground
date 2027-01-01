# Installs Luaground into People Playground. Run it again after a game update if the loader stops working.
# What it does: copies one dll, adds one line to two of the game's start lists (after saving the originals), copies the mods you name.
param(
  [string]$Game = '',
  [string]$Dll = (Join-Path $PSScriptRoot 'Luaground.dll'),
  [string[]]$Mods = @(),
  [switch]$Remove
)
$ErrorActionPreference = 'Stop'
if (-not $Game) {                        # looks in all Steam libraries, like the installer
  $steam = @((Get-ItemProperty 'HKCU:\Software\Valve\Steam' -ErrorAction SilentlyContinue).SteamPath,
    (Get-ItemProperty 'HKLM:\SOFTWARE\WOW6432Node\Valve\Steam' -ErrorAction SilentlyContinue).InstallPath, 'C:\Program Files (x86)\Steam') | Where-Object { $_ }
  $libraries = foreach ($s in $steam) {
    $s; $v = "$s\steamapps\libraryfolders.vdf"
    if (Test-Path -LiteralPath $v) { [regex]::Matches([IO.File]::ReadAllText($v), '"path"\s*"([^"]+)"') | ForEach-Object { $_.Groups[1].Value.Replace('\\', '\') } }
  }
  $Game = $libraries | ForEach-Object { "$_\steamapps\common\People Playground" } | Where-Object { Test-Path -LiteralPath "$_\People Playground_Data\ScriptingAssemblies.json" } | Select-Object -Last 1
  if (-not $Game) { throw 'Could not find the game. Open a command prompt in this folder and run: Install.bat -Game "D:\Steam\steamapps\common\People Playground" (with your own path)' }
}
"Game: $Game"
$data = Join-Path $Game 'People Playground_Data'
$managed = Join-Path $data 'Managed'
$own = Join-Path $Game 'Luaground'
$backup = Join-Path $own 'backup'
$listA = Join-Path $data 'ScriptingAssemblies.json'
$listB = Join-Path $data 'RuntimeInitializeOnLoads.json'
$entry = '{"assemblyName":"Luaground","nameSpace":"Luaground","className":"Boot","methodName":"Init","loadTypes":1,"isUnityClass":false}'
$utf8 = New-Object System.Text.UTF8Encoding($false)

foreach ($f in $listA, $listB, (Join-Path $managed 'Assembly-CSharp.dll')) { if (-not (Test-Path -LiteralPath $f)) { throw "This does not look like the game folder, missing: $f" } }
if (Get-Process | Where-Object { $_.ProcessName -eq 'People Playground' }) { throw 'Please close People Playground first.' }

function Read-List($path) { [IO.File]::ReadAllText($path, $utf8) }
function Remove-Entry($a, $b) {          # the lists without our line, whatever state they were in
  $names = [regex]::Match($a, '"names"\s*:\s*\[(.*?)\]').Groups[1].Value
  $items = @([regex]::Matches($names, '"[^"]*"') | ForEach-Object Value)
  $at = [Array]::IndexOf($items, '"Luaground.dll"')
  if ($at -ge 0) {
    $types = @([regex]::Match($a, '"types"\s*:\s*\[(.*?)\]').Groups[1].Value -split ',')
    $keepN = @(for ($i = 0; $i -lt $items.Count; $i++) { if ($i -ne $at) { $items[$i] } })
    $keepT = @(for ($i = 0; $i -lt $types.Count; $i++) { if ($i -ne $at) { $types[$i] } })
    $a = [regex]::Replace($a, '("names"\s*:\s*\[).*?(\])', { param($m) $m.Groups[1].Value + ($keepN -join ',') + $m.Groups[2].Value })
    $a = [regex]::Replace($a, '("types"\s*:\s*\[).*?(\])', { param($m) $m.Groups[1].Value + ($keepT -join ',') + $m.Groups[2].Value })
  }
  $ours = '\{[^{}]*"assemblyName"\s*:\s*"Luaground"[^{}]*\}'
  $b = [regex]::Replace($b, "\s*,\s*$ours", '')
  $b = [regex]::Replace($b, "$ours\s*,?", '')
  return $a, $b
}
function Test-Lists($a, $b, [bool]$with) {
  $x = $a | ConvertFrom-Json; $y = $b | ConvertFrom-Json
  if ($x.names.Count -ne $x.types.Count) { throw 'The assembly list would be damaged, nothing was changed.' }
  $n = @($x.names | Where-Object { $_ -eq 'Luaground.dll' }).Count; $m = @($y.root | Where-Object { $_.assemblyName -eq 'Luaground' }).Count
  $want = [int]$with
  if ($n -ne $want -or $m -ne $want) { throw 'The start list would be damaged, nothing was changed.' }
}
function Clear-ReadOnly($path) { if (Test-Path -LiteralPath $path) { (Get-Item -LiteralPath $path).IsReadOnly = $false } }
function Test-Free($path) {              # before anything is changed: can it be written at all?
  if (-not (Test-Path -LiteralPath $path)) { return }
  Clear-ReadOnly $path
  try { [IO.File]::Open($path, 'Open', 'ReadWrite', 'None').Close() } catch { throw "Another program is using $path. Nothing was changed." }
}
function Write-Safe($path, $text) {      # write next to it first, then swap, so a crash never leaves half a file
  $tmp = "$path.new"; [IO.File]::WriteAllText($tmp, $text, $utf8)
  Clear-ReadOnly $path
  [IO.File]::Replace($tmp, $path, [NullString]::Value)
}

$cleanA, $cleanB = Remove-Entry (Read-List $listA) (Read-List $listB)
Test-Lists $cleanA $cleanB $false
foreach ($f in $listA, $listB, (Join-Path $managed 'Luaground.dll')) { Test-Free $f }

if ($Remove) {
  Write-Safe $listB $cleanB; Write-Safe $listA $cleanA      # never a start entry for a library that is not listed
  $d = Join-Path $managed 'Luaground.dll'; if (Test-Path -LiteralPath $d) { Remove-Item -LiteralPath $d }
  'Luaground is removed. Your Mods folder was left alone.'
  return
}

if (-not (Test-Path -LiteralPath $Dll)) { throw "Missing: $Dll" }
$newA = [regex]::Replace($cleanA, '("names"\s*:\s*\[.*?)(\])', { param($m) $m.Groups[1].Value + ',"Luaground.dll"' + $m.Groups[2].Value })
$newA = [regex]::Replace($newA, '("types"\s*:\s*\[.*?)(\])', { param($m) $m.Groups[1].Value + ',16' + $m.Groups[2].Value })
$end = $cleanB.LastIndexOf(']'); $glue = if (($cleanB | ConvertFrom-Json).root.Count -gt 0) { ',' } else { '' }
$newB = $cleanB.Substring(0, $end) + $glue + $entry + $cleanB.Substring($end)
Test-Lists $newA $newB $true

New-Item -ItemType Directory -Force $backup | Out-Null
[IO.File]::WriteAllText((Join-Path $backup 'ScriptingAssemblies.json'), $cleanA, $utf8)
[IO.File]::WriteAllText((Join-Path $backup 'RuntimeInitializeOnLoads.json'), $cleanB, $utf8)
Copy-Item -LiteralPath $Dll (Join-Path $managed 'Luaground.dll') -Force
Write-Safe $listA $newA; Write-Safe $listB $newB

foreach ($m in $Mods) {
  $src = (Resolve-Path -LiteralPath $m).Path.TrimEnd('\')
  if (-not (Test-Path -LiteralPath (Join-Path $src 'mod.json'))) { throw "Not a mod folder: $src" }
  $info = Get-Content -LiteralPath (Join-Path $src 'mod.json') -Raw | ConvertFrom-Json
  $to = Join-Path (Join-Path $Game 'Mods') ($info.Name -replace '[^\w \-]', '')
  if (Test-Path -LiteralPath $to) {
    $old = Get-Content -LiteralPath (Join-Path $to 'mod.json') -Raw -ErrorAction SilentlyContinue | ConvertFrom-Json
    if ($old.Identifier -ne $info.Identifier) { throw "Another mod is already in $to" }
    $null = robocopy $src $to /MIR /R:2 /W:1 /NJH /NJS /NP /NFL /NDL
  } else { $null = robocopy $src $to /E /R:2 /W:1 /NJH /NJS /NP /NFL /NDL }
  if ($LASTEXITCODE -ge 8) { throw "Copying $($info.Name) failed" }
  "Installed mod: $($info.Name) $($info.Version)"
}
'Luaground is installed. In the game: Mods, then Enable.'
$global:LASTEXITCODE = 0
