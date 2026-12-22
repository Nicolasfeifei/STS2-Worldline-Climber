#requires -Version 7.4
param(
    [string]$GameDir = "",
    [string]$ModelsDir = "D:\SpireNetModels",
    [string]$PythonHome = "D:\SpireAdvisorHome",
    [switch]$LaunchGame
)

$ErrorActionPreference = "Stop"
$AdvisorUrl = "https://github.com/YuuLuo/spire-advisor/releases/download/v1.9.0/SpireAdvisor-v1.9.0-STS2-v0.115.0.zip"
$AdvisorSha = "535f0d13cb6ba81ae1c970c23f01cdf7ad34c0d748e78d99faf06423a000e9c9"
$WeightUrl = "https://github.com/YuuLuo/spirenet/releases/download/v2.2/IRONCLAD-s49r4-h18-v97070-ema.pt"
$WeightSha = "c79ee4cafc1fa5939378eabb4855670184c4fb885fea640bbd6e367475a60222"
$PackageRoot = $PSScriptRoot

function Get-Sha256([string]$Path) {
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function Save-Json([string]$Path, [object]$Value) {
    $parent = Split-Path -Parent $Path
    if ($parent) { New-Item -ItemType Directory -Force -Path $parent | Out-Null }
    $Value | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath $Path -Encoding UTF8
}

function Get-GameDirectory([string]$Explicit) {
    if ($Explicit) { return $Explicit }
    $steam = (Get-ItemProperty -LiteralPath "HKCU:\Software\Valve\Steam" -Name SteamPath).SteamPath
    $library = Join-Path $steam "steamapps\libraryfolders.vdf"
    $paths = @($steam)
    if (Test-Path -LiteralPath $library) {
        $content = Get-Content -LiteralPath $library -Raw
        $paths += [regex]::Matches($content, '"path"\s+"([^"]+)"') | ForEach-Object { $_.Groups[1].Value.Replace('\\', '\') }
    }
    foreach ($path in $paths) {
        $candidate = Join-Path $path "steamapps\common\Slay the Spire 2"
        if (Test-Path -LiteralPath (Join-Path $candidate "release_info.json")) { return $candidate }
    }
    throw "Slay the Spire 2 was not found. Pass -GameDir explicitly."
}

function Download-Verified([string]$Url, [string]$Destination, [string]$ExpectedSha) {
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $Destination) | Out-Null
    Invoke-WebRequest -Uri $Url -OutFile $Destination -UseBasicParsing
    $actual = Get-Sha256 $Destination
    if ($actual -ne $ExpectedSha) { throw "SHA-256 mismatch for ${Destination}: $actual" }
}

$GameDir = Get-GameDirectory $GameDir
$release = Get-Content -LiteralPath (Join-Path $GameDir "release_info.json") -Raw | ConvertFrom-Json
if ($release.version -ne "v0.115.0") { throw "Game version $($release.version) is unsupported; v0.115.0 is required." }
$mods = Join-Path $GameDir "mods"
$backup = Join-Path $GameDir ("mod-backups\neural-bridge-" + (Get-Date -Format "yyyyMMdd-HHmmss"))
New-Item -ItemType Directory -Force -Path $backup, $mods, $ModelsDir, $PythonHome | Out-Null
$work = Join-Path $backup "work"
New-Item -ItemType Directory -Force -Path $work | Out-Null

$settingsPath = Get-ChildItem -LiteralPath (Join-Path $env:APPDATA "SlayTheSpire2\steam") -Recurse -Filter settings.save -ErrorAction SilentlyContinue |
    Sort-Object LastWriteTime -Descending | Select-Object -First 1 -ExpandProperty FullName
if ($settingsPath) { Copy-Item -LiteralPath $settingsPath -Destination (Join-Path $backup "settings.save") }
$pilotPath = Join-Path $env:APPDATA "SlayTheSpire2\run_pilot_settings.json"
if (Test-Path -LiteralPath $pilotPath) { Copy-Item -LiteralPath $pilotPath -Destination (Join-Path $backup "run_pilot_settings.json") }
foreach ($name in @("SpireAdvisor", "NeuralBridge", "CombatSolver", "STS2-RitsuLib")) {
    $target = Join-Path $mods $name
    if (Test-Path -LiteralPath $target) { Move-Item -LiteralPath $target -Destination (Join-Path $backup $name) }
}

try {
    $advisorZip = Join-Path $work "advisor.zip"
    Download-Verified $AdvisorUrl $advisorZip $AdvisorSha
    Expand-Archive -LiteralPath $advisorZip -DestinationPath $work -Force
    $advisorSource = Join-Path $work "SpireAdvisor-v1.9.0-STS2-v0.115.0\mod\SpireAdvisor"
    Copy-Item -LiteralPath $advisorSource -Destination (Join-Path $mods "SpireAdvisor") -Recurse
    Copy-Item -LiteralPath (Join-Path $PackageRoot "CombatSolver") -Destination (Join-Path $mods "CombatSolver") -Recurse
    Copy-Item -LiteralPath (Join-Path $PackageRoot "NeuralBridge") -Destination (Join-Path $mods "NeuralBridge") -Recurse
    Copy-Item -LiteralPath (Join-Path $PackageRoot "STS2-RitsuLib") -Destination (Join-Path $mods "STS2-RitsuLib") -Recurse

    $weightTarget = Join-Path $ModelsDir "IRONCLAD-s49r4-h18-v97070-ema.pt"
    if (-not (Test-Path -LiteralPath $weightTarget) -or (Get-Sha256 $weightTarget) -ne $WeightSha) {
        Download-Verified $WeightUrl $weightTarget $WeightSha
    }

    $configPath = Join-Path $mods "SpireAdvisor\SpireAdvisor.config.json"
    $config = @{}
    if (Test-Path -LiteralPath $configPath) {
        Copy-Item -LiteralPath $configPath -Destination (Join-Path $backup "SpireAdvisor.config.json")
        $config = Get-Content -LiteralPath $configPath -Raw | ConvertFrom-Json -AsHashtable
    }
    $config.server_python = Join-Path $PythonHome "py311\python.exe"
    $config.models_dir = $ModelsDir
    $config.server_host = "127.0.0.1"
    $config.server_port = 47800
    $config.auto_manage_server = $true
    $config.autoplay_enabled = $false
    $config.autoplay_auto_restart = $false
    Save-Json $configPath $config

    if ($settingsPath) {
        $settings = Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json -AsHashtable
        $modList = @($settings.mod_settings.mod_list)
        foreach ($id in @("SpireAdvisor", "NeuralBridge", "CombatSolver", "STS2-RitsuLib")) {
            $modList = @($modList | Where-Object { -not ($_.id -eq $id -and $_.source -eq "mods_directory") })
            $modList += @{ id = $id; is_enabled = $true; source = "mods_directory" }
        }
        $settings.mod_settings.mod_list = $modList
        $settings.mod_settings.mods_enabled = $true
        Save-Json $settingsPath $settings
    }

    $pilot = @{}
    if (Test-Path -LiteralPath $pilotPath) { $pilot = Get-Content -LiteralPath $pilotPath -Raw | ConvertFrom-Json -AsHashtable }
    $pilot.masterEnabled = $true
    $pilot.autoEnterRooms = $true
    $pilot.playerChoosesEvents = $false
    $pilot.neuralBridgeEnabled = $true
    foreach ($name in @("neuralMapEnabled", "neuralRewardsEnabled", "neuralCardSelectionEnabled", "neuralShopEnabled", "neuralEventsEnabled", "neuralRestEnabled", "neuralTreasureEnabled")) {
        $pilot[$name] = $true
    }
    Save-Json $pilotPath $pilot

    $serverScript = Join-Path $mods "SpireAdvisor\server\start_server.ps1"
    $env:SPIREADVISOR_HOME = $PythonHome
    $env:SPIREADVISOR_VENV = Join-Path $PythonHome "venv"
    $arguments = @(
        "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", ('"' + $serverScript + '"'),
        "-Ckpt", ('"' + $weightTarget + '"'), "-Device", "cpu", "-ParentPid", "0"
    )
    Start-Process -FilePath (Get-Command pwsh).Source -ArgumentList $arguments -WindowStyle Normal

    $receipt = @{
        status = "installed"
        gameVersion = $release.version
        advisorVersion = "1.9.0"
        bridgeVersion = "1.0.2"
        combatSolverVersion = "1.4.0"
        weightSha256 = $WeightSha
        modelsDir = $ModelsDir
        pythonHome = $PythonHome
        backup = $backup
    }
    Save-Json (Join-Path $backup "install-receipt.json") $receipt
    Write-Host "Neural bridge installed. Wait for the inference server to show READY, then start the game."
    Write-Host "Backup: $backup"
    if ($LaunchGame) { Start-Process "steam://rungameid/2868840" }
} catch {
    foreach ($name in @("SpireAdvisor", "NeuralBridge", "CombatSolver", "STS2-RitsuLib")) {
        $target = Join-Path $mods $name
        $saved = Join-Path $backup $name
        if (Test-Path -LiteralPath $target) { Remove-Item -LiteralPath $target -Recurse -Force }
        if (Test-Path -LiteralPath $saved) { Move-Item -LiteralPath $saved -Destination $target }
    }
    throw
}
