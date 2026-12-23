# Builds the Windows player and publishes it as a GitHub release, which Nwah Launcher installs.
# Usage:  powershell -ExecutionPolicy Bypass -File Tools\Release\publish.ps1 -Notes "What changed"
param(
    [string]$Version,          # e.g. 1.0.0. Left out: the last release with its last number raised by one.
    [string]$Notes = "Bug fixes and improvements.",
    [switch]$SkipBuild,        # publish what is already in Builds\Windows
    [switch]$PackageOnly       # stop after making the zip: nothing is committed or published
)
$ErrorActionPreference = 'Stop'

$root = Split-Path (Split-Path $PSScriptRoot)
$repo = 'DunchCraft/Dunch-RPG-Dungeon'
$unity = 'C:\Program Files\Unity\Hub\Editor\6000.7.1f1\Editor\Unity.exe'
$player = Join-Path $root 'Builds\Windows'
$zip = Join-Path $root 'Builds\Release\Aetherfall-Windows.zip'
$settings = Join-Path $root 'ProjectSettings\ProjectSettings.asset'

function Assert-LastExit($what) { if ($LASTEXITCODE -ne 0) { throw "$what failed (exit code $LASTEXITCODE)" } }

# 1. Version
$released = @(gh release list --repo $repo --limit 100 --json tagName | ConvertFrom-Json | ForEach-Object { $_ } | ForEach-Object { $_.tagName })
Assert-LastExit 'Reading the releases from GitHub'
if (-not $Version) {
    $numbers = @($released | Where-Object { $_ -match '^v\d+\.\d+\.\d+$' } | ForEach-Object { [version]$_.Substring(1) } | Sort-Object)
    if ($numbers.Count -eq 0) {
        $Version = ([regex]::Match([IO.File]::ReadAllText($settings), 'bundleVersion: (\S+)')).Groups[1].Value
    } else {
        $last = $numbers[-1]
        $Version = '{0}.{1}.{2}' -f $last.Major, $last.Minor, ($last.Build + 1)
    }
}
if ($Version -notmatch '^\d+\.\d+\.\d+$') { throw "Version '$Version' is not of the form 1.2.3" }
if (-not $PackageOnly -and $released -contains "v$Version") { throw "Release v$Version already exists" }
Write-Host "Version $Version"

# 2. Build
if (-not $SkipBuild) {
    $open = Get-CimInstance Win32_Process -Filter "Name='Unity.exe'" |
        Where-Object { $_.CommandLine -and ($_.CommandLine.Replace('/', '\') -like "*$root*") }
    if ($open) { throw 'Close the Unity editor first: it holds this project open.' }
    $text = [IO.File]::ReadAllText($settings)
    [IO.File]::WriteAllText($settings, ($text -replace '(?m)^(  bundleVersion: )\S+', "`${1}$Version"), (New-Object Text.UTF8Encoding $false))
    $log = Join-Path $root 'Logs\release-build.log'
    New-Item -ItemType Directory -Force (Split-Path $log) | Out-Null
    Write-Host "Building (several minutes, log: $log)"
    $run = Start-Process -FilePath $unity -Wait -PassThru -ArgumentList @(
        '-batchmode', '-quit', '-projectPath', "`"$root`"",
        '-executeMethod', 'Aetherfall.EditorTools.TabletopBuilder.BuildWindows', '-logFile', "`"$log`"")
    if ($run.ExitCode -ne 0) { throw "The build failed. See $log" }
}
if (-not (Test-Path (Join-Path $player 'Aetherfall.exe'))) { throw "No player at $player" }

# 3. Zip the player's contents (Aetherfall.exe at the top), leaving out Unity's "do not ship" folders
New-Item -ItemType Directory -Force (Split-Path $zip) | Out-Null
if (Test-Path $zip) { Remove-Item $zip -Force }
$items = @(Get-ChildItem $player | Where-Object { $_.Name -notmatch 'DoNotShip|DontShipItWithYourGame' } | ForEach-Object { $_.Name })
Write-Host 'Zipping'
& "$env:SystemRoot\System32\tar.exe" -a -c -f $zip -C $player @items
Assert-LastExit 'Zipping'
Write-Host ('{0} ({1:N0} MB)' -f $zip, ((Get-Item $zip).Length / 1MB))
if ($PackageOnly) { return }

# 4. Push the source that was built
git -C $root add -A
Assert-LastExit 'git add'
git -C $root diff --cached --quiet
if ($LASTEXITCODE -ne 0) {
    git -C $root commit -q -m "Release v$Version"
    Assert-LastExit 'git commit'
}
git -C $root push -q origin HEAD
Assert-LastExit 'git push'

# 5. Release. gh keeps it a draft until the upload has finished, so the launcher never sees half a release.
$commit = git -C $root rev-parse HEAD
gh release create "v$Version" $zip --repo $repo --target $commit --title "Aetherfall $Version" --notes $Notes
Assert-LastExit 'Creating the release'
Write-Host "Published v$Version. Nwah Launcher offers it at its next sync."
