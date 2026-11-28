# Builds the Linux dedicated server, packs it into a container, pushes it to Edgegap's registry and points one app
# version per game mode at it (teams, banner, domination, ramroyale), as edgegap-matchmaker.json expects.
#
# Needs: the Linux Dedicated Server module in Unity 6000.5.2f1, Docker Desktop running, an Edgegap account with an
# application named $App, and these environment variables (Edgegap dashboard):
#   EDGEGAP_API_TOKEN        API token (Profile > API tokens), sent as "token <value>"
#   EDGEGAP_REGISTRY_PROJECT the container registry project (Container Registry page)
#   EDGEGAP_REGISTRY_USER / EDGEGAP_REGISTRY_TOKEN  the registry credentials (same page)
#
#   .\Server\deploy-edgegap.ps1 -Tag 2026.10.30            # build, push, update the four versions
#   .\Server\deploy-edgegap.ps1 -Tag 2026.10.30 -SkipBuild # reuse Builds/LinuxServer
param(
    [Parameter(Mandatory = $true)][string]$Tag,
    [string]$App = "winging-it",
    [switch]$SkipBuild
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent
$builds = Join-Path $root "Builds"
$unity = "C:\Program Files\Unity\Hub\Editor\6000.5.2f1\Editor\Unity.exe"

foreach ($v in "EDGEGAP_API_TOKEN", "EDGEGAP_REGISTRY_PROJECT", "EDGEGAP_REGISTRY_USER", "EDGEGAP_REGISTRY_TOKEN") {
    if (-not [Environment]::GetEnvironmentVariable($v)) { throw "Set $v first (see the top of this script)." }
}

if (-not $SkipBuild) {
    Write-Host "Building the Linux server (the Editor must be closed for a batch build)..."
    & $unity -batchmode -quit -projectPath $root -executeMethod WingingIt.Editor.PlayerBuilder.BuildLinuxServer -logFile (Join-Path $builds "linux-server-build.log") | Out-Null
    if (-not (Test-Path (Join-Path $builds "LinuxServer\PlanesServer.x86_64"))) { throw "No server build; see Builds\linux-server-build.log" }
}

$image = "registry.edgegap.com/$($env:EDGEGAP_REGISTRY_PROJECT)/planes-server"
Copy-Item (Join-Path $PSScriptRoot "boot.sh") $builds -Force
# boot.sh must keep Unix line endings inside the container
$boot = Join-Path $builds "boot.sh"
[IO.File]::WriteAllText($boot, ([IO.File]::ReadAllText($boot) -replace "`r`n", "`n"))

docker build -f (Join-Path $PSScriptRoot "Dockerfile") -t "${image}:$Tag" $builds
if ($LASTEXITCODE) { throw "docker build failed" }
$env:EDGEGAP_REGISTRY_TOKEN | docker login registry.edgegap.com -u $env:EDGEGAP_REGISTRY_USER --password-stdin
if ($LASTEXITCODE) { throw "docker login failed" }
docker push "${image}:$Tag"
if ($LASTEXITCODE) { throw "docker push failed" }

$headers = @{ Authorization = "token $($env:EDGEGAP_API_TOKEN)" }
$modes = @{ teams = "Teams"; banner = "Banner"; domination = "Domination"; ramroyale = "RamRoyale" }
foreach ($version in $modes.Keys) {
    $body = @{
        name              = $version
        docker_repository = "registry.edgegap.com"
        docker_image      = "$($env:EDGEGAP_REGISTRY_PROJECT)/planes-server"
        docker_tag        = $Tag
        private_username  = $env:EDGEGAP_REGISTRY_USER
        private_token     = $env:EDGEGAP_REGISTRY_TOKEN
        req_cpu           = 1024
        req_memory        = 2048
        req_video         = 0
        max_duration      = 60
        ports             = @(@{ port = 7777; protocol = "UDP"; to_check = $false; tls_upgrade = $false; name = "gameport" })
        envs              = @(
            @{ key = "MODE"; value = $modes[$version]; is_secret = $false },
            @{ key = "EXIT_WHEN_EMPTY"; value = "120"; is_secret = $false }
        )
    } | ConvertTo-Json -Depth 5
    $url = "https://api.edgegap.com/v1/app/$App/version"
    try {
        Invoke-RestMethod -Method Patch -Uri "$url/$version" -Headers $headers -ContentType "application/json" -Body $body | Out-Null
        Write-Host "Updated app version $version -> $Tag"
    } catch {
        Invoke-RestMethod -Method Post -Uri $url -Headers $headers -ContentType "application/json" -Body $body | Out-Null
        Write-Host "Created app version $version -> $Tag"
    }
}
Write-Host "Done. Start the matchmaker from Server\edgegap-matchmaker.json, then put its API URL and client token in Assets\_Project\Resources\Online.json."
