# Builds a FlowDesk release. Nothing is uploaded: the files to publish end up in Releases\upload-<version>.
#   .\release.ps1 1.0.1
param(
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [string]$Output
)
$ErrorActionPreference = 'Stop'
if (-not $Output) { $Output = Join-Path $PSScriptRoot 'Releases' }
function Assert-Ok([string]$step) { if ($LASTEXITCODE -ne 0) { throw "$step failed (exit code $LASTEXITCODE)." } }

$feedPath = Join-Path $Output 'releases.win.json'
if (Test-Path $feedPath) {
    $newest = (Get-Content $feedPath -Raw | ConvertFrom-Json).Assets | ForEach-Object { [version]$_.Version } | Sort-Object | Select-Object -Last 1
    if ($newest -and [version]$Version -le $newest) { throw "Version $Version must be higher than the last one, $newest." }
}

Push-Location $PSScriptRoot
try {
    $app = Join-Path $PSScriptRoot 'obj\publish'
    if (Test-Path $app) { Remove-Item $app -Recurse -Force }

    Write-Host "Building FlowDesk $Version"
    dotnet publish FlowDesk.csproj -c Release -r win-x64 --self-contained true -p:Version=$Version -p:DebugType=none -o $app --nologo -v q
    Assert-Ok 'The build'

    Write-Host 'Running the checks'
    $runs = '--selftest', '--verify' | ForEach-Object { Start-Process "$app\FlowDesk.exe" $_ -PassThru -WindowStyle Hidden }
    $runs | ForEach-Object { $null = $_.Handle; $_.WaitForExit() }
    if ($runs | Where-Object ExitCode -ne 0) { throw "Some checks failed. See the result files in $app." }
    Remove-Item "$app\selftest-result.txt", "$app\verify-result.txt" -ErrorAction SilentlyContinue

    Write-Host 'Making the installer'
    dotnet tool restore | Out-Null
    Assert-Ok 'Getting the installer tool'
    # The id is also the install folder. It must never be "FlowDesk": that folder holds people's sessions.
    dotnet vpk pack --packId FlowDeskApp --packTitle FlowDesk --packAuthors neo9n --packVersion $Version `
        --packDir $app --mainExe FlowDesk.exe --icon Assets\flowdesk.ico --runtime win-x64 --noPortable --outputDir $Output
    Assert-Ok 'Making the installer'
}
finally { Pop-Location }

# Collect only what belongs to this version.
$upload = Join-Path $Output "upload-$Version"
New-Item -ItemType Directory -Force $upload | Out-Null
$feed = Get-Content $feedPath -Raw | ConvertFrom-Json
$mine = @($feed.Assets | Where-Object Version -eq $Version)
$mine | ForEach-Object { Copy-Item (Join-Path $Output $_.FileName) $upload }
Copy-Item (Join-Path $Output 'FlowDeskApp-win-Setup.exe') $upload
[IO.File]::WriteAllText((Join-Path $upload 'releases.win.json'), (ConvertTo-Json @{ Assets = $mine } -Depth 9))

Write-Host "`nReady: $upload" -ForegroundColor Green
Get-ChildItem $upload | ForEach-Object { '  {0}  {1:N1} MB' -f $_.Name, ($_.Length / 1MB) }
Write-Host "`nTo publish it, create a GitHub release with the tag v$Version and attach every file above."
