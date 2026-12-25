#!/usr/bin/env pwsh
# Publiceert de app naar artifacts/site, precies zoals GitHub Pages hem krijgt.
param(
    [string] $BasePath = '/runners-app/'
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

$root = Split-Path $PSScriptRoot -Parent
$output = Join-Path $root 'artifacts/publish'
$site = Join-Path $root 'artifacts/site'

# Restanten van een vorige keer horen niet op de site.
foreach ($directory in $output, $site) {
    if (Test-Path $directory) { Remove-Item $directory -Recurse -Force }
}

dotnet publish (Join-Path $root 'src/RunnersApp.Web/RunnersApp.Web.csproj') --configuration Release --output $output
Move-Item (Join-Path $output 'wwwroot') $site
dotnet run (Join-Path $PSScriptRoot 'prepare-site.cs') -- $site $BasePath
