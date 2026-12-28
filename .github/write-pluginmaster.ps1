# Writes the list Dalamud reads (a custom plugin repository) from the manifest of the build.
param(
    [Parameter(Mandatory)] [string] $Manifest,
    [Parameter(Mandatory)] [string] $Output
)

$ErrorActionPreference = 'Stop'
$plugin = Get-Content $Manifest -Raw | ConvertFrom-Json -AsHashtable
$download = "$($plugin.RepoUrl)/releases/download/v$($plugin.AssemblyVersion)/latest.zip"

$plugin.IconUrl = $plugin.RepoUrl.Replace('https://github.com/', 'https://raw.githubusercontent.com/') + '/main/icon.png'
$plugin.DownloadLinkInstall = $download
$plugin.DownloadLinkUpdate = $download
$plugin.LastUpdate = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()

ConvertTo-Json -InputObject @($plugin) -Depth 5 | Set-Content $Output -Encoding utf8NoBOM
