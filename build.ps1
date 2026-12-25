param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'artifacts\SingleFile'))
$ErrorActionPreference = 'Stop'
& (Join-Path $PSScriptRoot 'build-single-file.ps1') -OutputDirectory $OutputDirectory
