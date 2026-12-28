# Builds dist\TouchpadTray.exe (portable), dist\TouchpadTray-Setup.exe (installer) and dist\SHA256SUMS.txt.
# Uses the C# compiler that ships with Windows, nothing else to install.
$ErrorActionPreference = 'Stop'
$src  = Join-Path $PSScriptRoot 'TouchpadTray.cs'
$dist = Join-Path $PSScriptRoot 'dist'
$csc  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) { throw "C# compiler not found: $csc" }

New-Item -ItemType Directory -Force $dist | Out-Null
$exe = Join-Path $dist 'TouchpadTray.exe'
$ico = Join-Path $dist 'TouchpadTray.ico'

function Compile([string[]] $extra) {
    & $csc /nologo /optimize+ /target:winexe $extra "/out:$exe" $src
    if ($LASTEXITCODE -ne 0) { throw 'Compilation failed' }
}

# The program draws its own icon: build once, export the icon, then build again with it.
Compile @()
$p = Start-Process $exe -ArgumentList '/makeicon', "`"$ico`"" -Wait -PassThru
if ($p.ExitCode -ne 0 -or -not (Test-Path $ico)) { throw 'Could not create the icon' }
Compile @("/win32icon:$ico")
Remove-Item $ico

Copy-Item $exe (Join-Path $dist 'TouchpadTray-Setup.exe') -Force
Get-ChildItem $dist -Filter *.exe | Sort-Object Name | ForEach-Object {
    '{0}  {1}' -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLower(), $_.Name
} | Set-Content (Join-Path $dist 'SHA256SUMS.txt') -Encoding ascii
Get-Content (Join-Path $dist 'SHA256SUMS.txt')
