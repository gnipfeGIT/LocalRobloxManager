param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'artifacts\SingleFile'))
$ErrorActionPreference = 'Stop'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$resolvedOutput = [System.IO.Path]::GetFullPath($OutputDirectory)
Push-Location $PSScriptRoot
try {
    dotnet restore '.\LocalRobloxManager\LocalRobloxManager.csproj' --locked-mode -r win-x64 -p:PublishProfile=SingleFile -p:BundleDistribution=true
    if ($LASTEXITCODE -ne 0) { throw 'Dependency restore failed.' }
    dotnet publish '.\LocalRobloxManager\LocalRobloxManager.csproj' --no-restore -c Release -r win-x64 --self-contained true -p:PublishProfile=SingleFile -p:BundleDistribution=true -p:RestoreLockedMode=true -o $resolvedOutput
    if ($LASTEXITCODE -ne 0) { throw 'Single-file publishing failed.' }
    $files = @(Get-ChildItem -LiteralPath $resolvedOutput -Recurse -File)
    if ($files.Count -ne 1 -or $files[0].Name -ne 'LocalRobloxManager.exe') { throw 'Unexpected loose files in the output directory. Choose an empty output directory and rebuild.' }
    Write-Output "Built standalone EXE: $($files[0].FullName)"
} finally { Pop-Location }
