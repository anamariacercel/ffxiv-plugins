<#
.SYNOPSIS
Writes repo.json, the custom plugin repository Dalamud reads, from the
manifests the Release build leaves in src/<Plugin>/bin/Release/<Plugin>/.

.EXAMPLE
./scripts/make-repo.ps1 -Repository someone/FarmAdvisor -Tag v0.2.0
#>
param(
    # GitHub owner/name, for the download links.
    [Parameter(Mandatory)] [string] $Repository,
    # The release the zips are attached to.
    [Parameter(Mandatory)] [string] $Tag,
    [string[]] $Plugins = @('FarmAdvisor', 'BagAdvisor', 'SupplyAdvisor', 'LevelAdvisor'),
    [string] $Output = (Join-Path $PSScriptRoot '..\repo.json')
)

$ErrorActionPreference = 'Stop'
$root = Join-Path $PSScriptRoot '..'
$now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()

$entries = foreach ($name in $Plugins) {
    $manifestPath = Join-Path $root "src/$name/bin/Release/$name/$name.json"
    if (-not (Test-Path $manifestPath)) { throw "No manifest at $manifestPath. Build $name in Release first." }
    $m = Get-Content $manifestPath -Raw | ConvertFrom-Json
    $download = "https://github.com/$Repository/releases/download/$Tag/$name.zip"

    [ordered]@{
        Author              = $m.Author
        Name                = $m.Name
        InternalName        = $m.InternalName
        AssemblyVersion     = $m.AssemblyVersion
        TestingAssemblyVersion = $m.AssemblyVersion
        Punchline           = $m.Punchline
        Description         = $m.Description
        ApplicableVersion   = $m.ApplicableVersion
        Tags                = @($m.Tags)
        DalamudApiLevel     = $m.DalamudApiLevel
        RepoUrl             = "https://github.com/$Repository"
        IsHide              = $false
        IsTestingExclusive  = $false
        LastUpdate          = $now
        DownloadCount       = 0
        DownloadLinkInstall = $download
        DownloadLinkUpdate  = $download
        DownloadLinkTesting = $download
    }
}

# Always a JSON array, UTF-8 without a BOM.
$json = ConvertTo-Json -InputObject @($entries) -Depth 5
[IO.File]::WriteAllText([IO.Path]::GetFullPath($Output), $json + "`n", [Text.UTF8Encoding]::new($false))
Write-Host "Wrote $Output with $(@($entries).Count) plugin(s) for $Tag."
