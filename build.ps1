<#
  Builds the plugin and packages it as a Thunderstore/r2modman zip.

    .\build.ps1                         # build + package into .\dist
    .\build.ps1 -GameDir "D:\Steam\steamapps\common\Super Battle Golf"
    .\build.ps1 -InstallProfile Default # also copy the DLL into that r2modman profile
#>
param(
    [string]$GameDir = "C:\Program Files (x86)\Steam\steamapps\common\Super Battle Golf",
    [string]$InstallProfile = "",
    # Thunderstore-style team name. r2modman's "Import local mod" reads it from the zip name (Author-Name-Version.zip).
    [string]$Author = "abid1214"
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$env:DOTNET_CLI_TELEMETRY_OPTOUT = "1"
$env:DOTNET_NOLOGO = "1"

dotnet build "$root\SuperBattleGolfSplitScreen.csproj" -c Release "-p:GameDir=$GameDir"
if ($LASTEXITCODE -ne 0) { throw "Build failed" }

$manifest = Get-Content "$root\thunderstore\manifest.json" -Raw | ConvertFrom-Json
$name = $manifest.name
$version = $manifest.version_number

$stage = Join-Path $root "dist\stage"
if (Test-Path $stage) { Remove-Item -Recurse -Force $stage }
New-Item -ItemType Directory -Force $stage | Out-Null

Copy-Item "$root\thunderstore\manifest.json" $stage
Copy-Item "$root\thunderstore\icon.png" $stage
Copy-Item "$root\README.md" $stage
Copy-Item "$root\CHANGELOG.md" $stage
Copy-Item "$root\LICENSE" $stage
Copy-Item "$root\bin\Release\SuperBattleGolfSplitScreen.dll" $stage

$zip = Join-Path $root "dist\$Author-$name-$version.zip"
if (Test-Path $zip) { Remove-Item -Force $zip }
Compress-Archive -Path "$stage\*" -DestinationPath $zip
Remove-Item -Recurse -Force $stage
Write-Host "Packaged $zip"

if ($InstallProfile -ne "") {
    # Same folder r2modman's own import uses, so the two install routes never leave two copies.
    $pluginDir = Join-Path $env:APPDATA "r2modmanPlus-local\SuperBattleGolf\profiles\$InstallProfile\BepInEx\plugins\$Author-$name"
    if (-not (Test-Path (Split-Path $pluginDir -Parent))) {
        throw "r2modman profile '$InstallProfile' not found (expected $(Split-Path $pluginDir -Parent)). Create it in r2modman first."
    }
    New-Item -ItemType Directory -Force $pluginDir | Out-Null
    Copy-Item "$root\bin\Release\SuperBattleGolfSplitScreen.dll" $pluginDir -Force
    Write-Host "Installed into $pluginDir"
}
