<#
.SYNOPSIS
Offline-Test von PoV Tree Trim: Kernlogik gegen eine Attrappe, Bindung gegen die echte PathOfValheiman.dll.

.DESCRIPTION
- Baut mit -Build zuerst das Plugin, dann immer test\bin\TreeTrimTest.exe und test\bin\BindTest.exe (x64, .NET Framework 4).
- Startet weder Server noch Client und aendert nichts in den Testkopien. Aus client-pov721 (Pflicht) und client-pov7
  (PoV 7.0.2, nur Auskunft) wird nur gelesen.
- Kernlogik: test\TreeTrimTest.cs (Attrappe von PoVs Tooltip-Ablauf). Bindung: test\BindTest.cs ruft Refs.Resolve des
  gebauten Plugins auf und haengt die Harmony-Patches zur Probe ein; Code von Path of Valheiman wird nicht ausgefuehrt.
- Volle Ausgabe in test\out\; auf der Konsole nur Ergebnis- und FAIL-Zeilen.
- -Only: Testnamen der Kernlogik (Komma-Liste, * am Ende erlaubt), z. B. -Only '03*'.
#>
[CmdletBinding()]
param([string]$Only = '*', [switch]$Build, [switch]$Arbeit)   # -Arbeit: der Arbeitsstand in work\dist-<Version>\ (Build-PoVTreeTrim.ps1 -Arbeit)
$ErrorActionPreference = 'Stop'
$here = $PSScriptRoot
$tool = Split-Path -Parent $here
$root = Split-Path -Parent (Split-Path -Parent $tool)
if ($Build) { & (Join-Path $tool 'Build-PoVTreeTrim.ps1') -Arbeit:$Arbeit | Out-Null }

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$mods = Get-Content (Join-Path $root 'Tools\mods.json') -Raw | ConvertFrom-Json
$bep = $mods.packages | Where-Object { $_.kind -eq 'bepinex' } | Select-Object -First 1
$core = Join-Path $root ("downloads\{0}-{1}-{2}\extracted\BepInExPack_Valheim\BepInEx\core" -f $bep.namespace, $bep.name, $bep.version)
$runManaged = Join-Path $root 'client-pov721\valheim_Data\Managed'
$pov = [ordered]@{
  '721' = Join-Path $root 'client-pov721\BepInEx\plugins\treextr-PathOfValheiman\PathOfValheiman\PathOfValheiman.dll'
  '730' = Join-Path $root 'client-pov730\BepInEx\plugins\treextr-PathOfValheiman\PathOfValheiman\PathOfValheiman.dll'
  '702' = Join-Path $root 'client-pov7\BepInEx\plugins\treextr-PathOfValheiman\PathOfValheiman\PathOfValheiman.dll'
}
$pflicht = @('721', '730')    # unter diesen Staenden muss das Plugin voll arbeiten; die anderen sind nur Auskunft
$ver = [regex]::Match((Get-Content (Join-Path $tool 'src\PoVTreeTrim.cs') -Raw), 'PluginVersion\s*=\s*"([\d.]+)"').Groups[1].Value
$ourDll = Join-Path $tool "$(if ($Arbeit) { 'work\' })dist-$ver\Senfdeckel-PoVTreeTrim\PoVTreeTrim.dll"   # der Stand der Quelle in src\ (dist\ ist 1.0.0)
foreach ($f in @($ourDll, (Join-Path $runManaged 'assembly_valheim.dll'))) { if (-not (Test-Path $f)) { throw "Fehlt: $f" } }

$bin = Join-Path $here 'bin'; New-Item -ItemType Directory -Force $bin | Out-Null
$outDir = Join-Path $here 'out'; New-Item -ItemType Directory -Force $outDir | Out-Null

# ---- Kernlogik
$coreExe = Join-Path $bin 'TreeTrimTest.exe'
& $csc /nologo /target:exe /platform:x64 /codepage:65001 /warnaserror+ ("/out:" + $coreExe) (Join-Path $tool 'src\TrimCore.cs') (Join-Path $here 'TreeTrimTest.cs')
if ($LASTEXITCODE -ne 0) { throw 'TreeTrimTest.exe nicht kompiliert.' }

# ---- Bindung
$bindExe = Join-Path $bin 'BindTest.exe'
Copy-Item $ourDll (Join-Path $bin 'PoVTreeTrim.dll') -Force
& $csc /nologo /target:exe /platform:x64 /codepage:65001 /warnaserror+ ("/out:" + $bindExe) ("/r:" + (Join-Path $core '0Harmony.dll')) ("/r:" + $ourDll) (Join-Path $here 'BindTest.cs')
if ($LASTEXITCODE -ne 0) { throw 'BindTest.exe nicht kompiliert.' }

# Zwei Test-Kopien, damit .NET Framework die Valheim-Typen aufloesen kann, die PoVs Methoden ansprechen (Player usw.).
# Sie liegen nur in test\bin\ref und werden nie verteilt.
# 1. assembly_valheim.dll: .NET Framework kann Schnittstellen mit Default-Methoden nicht laden, damit auch Character und
#    Player nicht. Die Kopie laesst nur diese Schnittstellen-Eintraege an den Klassen weg.
# 2. UnityEngine.CoreModule.dll: UnityEngine.Object..cctor ruft eine native Methode, die es ausserhalb von Unity nicht gibt.
#    In der Kopie ist dieser eine statische Konstruktor leer.
$refDir = Join-Path $bin 'ref'; New-Item -ItemType Directory -Force $refDir | Out-Null
$stamp = Join-Path $refDir 'quelle.sha256.txt'
$srcHash = ((Get-FileHash (Join-Path $runManaged 'assembly_valheim.dll') -Algorithm SHA256).Hash + ' ' +
            (Get-FileHash (Join-Path $runManaged 'UnityEngine.CoreModule.dll') -Algorithm SHA256).Hash + ' v1')
if (-not (Test-Path (Join-Path $refDir 'assembly_valheim.dll')) -or -not (Test-Path (Join-Path $refDir 'UnityEngine.CoreModule.dll')) -or
    -not (Test-Path $stamp) -or ((Get-Content $stamp -Raw).Trim() -ne $srcHash)) {
  Add-Type -Path (Join-Path $core 'Mono.Cecil.dll')
  $res = New-Object Mono.Cecil.DefaultAssemblyResolver; $res.AddSearchDirectory($runManaged)
  $rp = New-Object Mono.Cecil.ReaderParameters; $rp.AssemblyResolver = $res; $rp.ReadingMode = [Mono.Cecil.ReadingMode]::Immediate
  $mod = [Mono.Cecil.ModuleDefinition]::ReadModule([System.IO.MemoryStream]::new([System.IO.File]::ReadAllBytes((Join-Path $runManaged 'assembly_valheim.dll'))), $rp)
  $bad = @{}
  foreach ($t in $mod.GetTypes()) { if ($t.IsInterface) { foreach ($md in $t.Methods) { if (-not $md.IsAbstract -and $md.Name -ne '.cctor') { $bad[$t.FullName] = 1 } } } }
  $n = 0
  foreach ($t in $mod.GetTypes()) { foreach ($i in @($t.Interfaces)) { if ($bad.ContainsKey($i.InterfaceType.FullName)) { [void]$t.Interfaces.Remove($i); $n++ } } }
  $mod.Write((Join-Path $refDir 'assembly_valheim.dll'))
  $mod = [Mono.Cecil.ModuleDefinition]::ReadModule([System.IO.MemoryStream]::new([System.IO.File]::ReadAllBytes((Join-Path $runManaged 'UnityEngine.CoreModule.dll'))), $rp)
  $cctor = $mod.GetType('UnityEngine.Object').Methods | Where-Object { $_.Name -eq '.cctor' }
  $cctor.Body.Instructions.Clear(); $cctor.Body.ExceptionHandlers.Clear(); $cctor.Body.Variables.Clear()
  $cctor.Body.GetILProcessor().Emit([Mono.Cecil.Cil.OpCodes]::Ret)
  $mod.Write((Join-Path $refDir 'UnityEngine.CoreModule.dll'))
  $res.Dispose()
  $srcHash | Set-Content $stamp -Encoding ASCII
  Write-Host ("Test-Kopien in test\bin\ref angelegt ({0} Schnittstellen-Eintraege weggelassen)" -f $n)
}

"Plugin: {0}  {1}" -f (Get-FileHash $ourDll -Algorithm SHA256).Hash, $ourDll | Write-Host
$fail = 0

$log = Join-Path $outDir 'kern.txt'
$ErrorActionPreference = 'Continue'
& $coreExe $Only 2>&1 | ForEach-Object { "$_" } | Set-Content $log -Encoding UTF8
$code = $LASTEXITCODE
$ErrorActionPreference = 'Stop'
if ($code -ne 0) { $fail++ }
Write-Host ("[Kern] Exit {0}" -f $code)
Get-Content $log | Where-Object { $_ -match '^(ERGEBNIS|FAIL|FEHLER)' } | Select-Object -First 40 | ForEach-Object { Write-Host "   $_" }

# ---- Fingerabdruck (Refs.Mark) an kleinen, hier erzeugten Assemblies: Compiler-Nummern egal, andere Ruempfe bemerkt
$markExe = Join-Path $bin 'MarkTest.exe'
& $csc /nologo /target:exe /platform:x64 /codepage:65001 /warnaserror+ ("/out:" + $markExe) ("/r:" + $ourDll) (Join-Path $here 'MarkTest.cs')
if ($LASTEXITCODE -ne 0) { throw 'MarkTest.exe nicht kompiliert.' }
$log = Join-Path $outDir 'fingerabdruck.txt'
$ErrorActionPreference = 'Continue'
& $markExe (@($core, $refDir, $runManaged, $bin) -join ';') (Join-Path $bin 'mark') 2>&1 | ForEach-Object { "$_" } | Set-Content $log -Encoding UTF8
$code = $LASTEXITCODE
$ErrorActionPreference = 'Stop'
if ($code -ne 0) { $fail++ }
Write-Host ("[Fingerabdruck] Exit {0}" -f $code)
Get-Content $log | Where-Object { $_ -match '^(ERGEBNIS|FAIL|FEHLER)' } | Select-Object -First 20 | ForEach-Object { Write-Host "   $_" }

foreach ($r in $pov.Keys) {
  $povDll = $pov[$r]
  if (-not (Test-Path $povDll)) { Write-Host "[Bindung $r] PoV-DLL fehlt: $povDll"; if ($pflicht -contains $r) { $fail++ }; continue }
  $mode = if ($pflicht -contains $r) { 'pflicht' } else { 'auskunft' }
  $dirs = @($core, $refDir, $runManaged, (Split-Path -Parent $povDll), $bin) -join ';'
  $log = Join-Path $outDir ("bindung-$r.txt")
  $ErrorActionPreference = 'Continue'
  & $bindExe $dirs $povDll $mode 2>&1 | ForEach-Object { "$_" } | Set-Content $log -Encoding UTF8
  $code = $LASTEXITCODE
  $ErrorActionPreference = 'Stop'
  if ($code -ne 0) { $fail++ }
  Write-Host ("[Bindung {0}, {1}] Exit {2}  PoV {3}" -f $r, $mode, $code, (Get-FileHash $povDll -Algorithm SHA256).Hash)
  Get-Content $log | Where-Object { $_ -match '^(ERGEBNIS|FAIL|FEHLER)|anders|MARKEN' } | Select-Object -First 20 | ForEach-Object { Write-Host "   $_" }
}
if ($fail -gt 0) { Write-Host "Fehlgeschlagene Laeufe: $fail"; exit 1 } else { Write-Host 'Alle Laeufe gruen.' }
