[CmdletBinding()]
param([switch]$NoRestore)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'overlay-controller-mlbb/overlay-controller-mlbb.csproj'
$buildId = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
$destination = Join-Path $PSScriptRoot "overlay-controller-mlbb/bin/Deliveries/$buildId"
New-Item -ItemType Directory -Path $destination | Out-Null

if (-not $NoRestore) {
    dotnet restore $project --runtime win-x64 -p:SelfContained=true
    if ($LASTEXITCODE) { throw 'Could not restore the Windows runtime and application dependencies.' }
}
foreach ($edition in 'Admin', 'Client') {
    $folder = Join-Path $destination $edition
    dotnet publish $project -c $edition -r win-x64 --self-contained true --no-restore -o $folder -p:DebugSymbols=false -p:DebugType=None
    if ($LASTEXITCODE) { throw "Could not publish the $edition edition." }
    if ($edition -eq 'Client' -and (Test-Path -LiteralPath (Join-Path $folder 'wwwroot/editor'))) {
        throw 'Editor files found in the Client publish folder.'
    }
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
$clientArchive = Join-Path $destination 'MLBB-Client-win-x64.zip'
[IO.Compression.ZipFile]::CreateFromDirectory((Join-Path $destination 'Client'), $clientArchive)
Write-Output (Join-Path $destination 'Admin/MLBB.Admin.exe')
Write-Output $clientArchive
