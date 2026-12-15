param(
    [switch]$SkipTests,
    [switch]$SkipInstaller
)

$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
Set-Location $root

$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet) {
    throw "The .NET SDK was not found in PATH. Install .NET 10 SDK first."
}

if (-not $SkipTests) {
    Write-Host "== Running core tests =="
    & $dotnet.Source test "tests\NetTime.Core.Tests\NetTime.Core.Tests.csproj" -c Release
    if ($LASTEXITCODE -ne 0) { throw "Tests failed." }
}

Write-Host "== Publishing Windows x64 binaries =="
$publishRoot = Join-Path $root "publish"
if (Test-Path $publishRoot) {
    Remove-Item $publishRoot -Recurse -Force
}

$projects = @(
    @{ Name = "NetTime.App"; Path = "src\NetTime.App\NetTime.App.csproj" },
    @{ Name = "NetTime.Service"; Path = "src\NetTime.Service\NetTime.Service.csproj" },
    @{ Name = "NetTime.ServiceConfig"; Path = "src\NetTime.ServiceConfig\NetTime.ServiceConfig.csproj" }
)

foreach ($project in $projects) {
    $out = Join-Path $publishRoot $project.Name
    Write-Host "Publishing $($project.Name) -> $out"
    & $dotnet.Source publish $project.Path `
        -c Release `
        -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:DebugType=None `
        -p:DebugSymbols=false `
        -o $out
    if ($LASTEXITCODE -ne 0) { throw "Publish failed for $($project.Name)." }
}

Write-Host "Published to $publishRoot"

if (-not $SkipInstaller) {
    $iscc = Get-Command iscc.exe -ErrorAction SilentlyContinue
    if ($iscc) {
        Write-Host "== Building Inno Setup installer =="
        & $iscc.Source "installer\NetTime.iss"
        if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed." }
        Write-Host "Installer written to $(Join-Path $root 'installer\dist')"
    } else {
        Write-Host "Inno Setup (iscc.exe) not found; skipping installer. Run installer\NetTime.iss manually if desired."
    }
}
