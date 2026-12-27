# Builds build\MudiTray.exe in the repository root. Needs the .NET 10 SDK.
#   -SelfContained  include .NET, for PCs without the .NET 10 Desktop Runtime (much larger file)
param([switch]$SelfContained)
$ErrorActionPreference = 'Stop'
$contained = $SelfContained.IsPresent.ToString().ToLower()
dotnet publish "$PSScriptRoot\MudiTray.csproj" -c Release -r win-x64 --self-contained $contained `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o "$PSScriptRoot\..\build"
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }
Write-Host "Built $(Resolve-Path "$PSScriptRoot\..\build\MudiTray.exe")"
