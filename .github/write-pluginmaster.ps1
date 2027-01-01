# Writes the list Dalamud reads (a custom plugin repository) from the manifest of the build.
param(
    [Parameter(Mandatory)] [string] $Manifest,
    [Parameter(Mandatory)] [string] $Output
)

$ErrorActionPreference = 'Stop'
$plugin = Get-Content $Manifest -Raw | ConvertFrom-Json -AsHashtable
$download = "$($plugin.RepoUrl)/releases/download/v$($plugin.AssemblyVersion)/latest.zip"

$plugin.DownloadLinkInstall = $download
$plugin.DownloadLinkUpdate = $download
$plugin.LastUpdate = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()

# What is new, shown by Dalamud under the update: the section of this version in CHANGELOG.md, without its Markdown.
$version = [regex]::Escape($plugin.AssemblyVersion)
$changelog = (Get-Content (Join-Path $PSScriptRoot '../CHANGELOG.md') -Raw) -replace "`r", ''
$section = [regex]::Match($changelog, "(?ms)^## \[?$version\]?(?:[ \t][^\n]*)?\n(.*?)(?=^## |\z)").Groups[1].Value
$section = $section -replace '(?m)^#+[ \t]+(.+)$', '$1:' -replace '\[([^\]]+)\]\([^)]+\)', '$1' -replace '\*\*|`', ''
$section = ($section -replace '\n{2,}(?=- )', "`n" -replace '\n{3,}', "`n`n").Trim()
if (-not $section) {
    throw "CHANGELOG.md says nothing about version $($plugin.AssemblyVersion)."
}

$plugin.Changelog = $section

ConvertTo-Json -InputObject @($plugin) -Depth 5 | Set-Content $Output -Encoding utf8NoBOM
