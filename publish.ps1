[CmdletBinding()]
param(
    [string]$Destination,
    [switch]$Package,
    [ValidatePattern('^[0-9]+\.[0-9]+\.[0-9]+$')][string]$Version,
    [ValidatePattern('^[A-Za-z0-9][A-Za-z0-9-]*/[A-Za-z0-9][A-Za-z0-9._-]*$')][string]$ReleaseRepository
)
if (-not $Destination) { $Destination = Join-Path $PSScriptRoot "dist" }
$ErrorActionPreference = 'Stop'
if (!$Version) {
    $desktop = [xml](Get-Content -LiteralPath (Join-Path $PSScriptRoot 'src\Desktop\Desktop.csproj') -Raw -Encoding UTF8)
    $Version = $desktop.Project.PropertyGroup.Version
}
$publishProperties = @("-p:Version=$Version")
if ($ReleaseRepository) { $publishProperties += "-p:ReleaseRepository=$ReleaseRepository" }
foreach ($project in @("Desktop","Cli")) {
    $file = Join-Path $PSScriptRoot "src\$project\$project.csproj"
    dotnet publish $file -c Release --self-contained false -o $Destination -p:DebugType=None -p:DebugSymbols=false --nologo @publishProperties
    if ($LASTEXITCODE -ne 0) {throw "Publish failed ($project)"}
}
foreach ($doc in @('README.md','CLI.md','SUB2API.md','LICENSE-lucide.txt')) {
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot $doc) -Destination $Destination -Force
}
Write-Output "Built Worklog.Desktop.exe and worklog.exe in $Destination"
if ($Package) {
    $architecture = [System.Runtime.InteropServices.RuntimeInformation]::ProcessArchitecture.ToString().ToLowerInvariant()
    $zip = Join-Path $PSScriptRoot "Worklog-Windows-$architecture.zip"
    # Only include application files. A user's exports may be next to the executable.
    $files = @(
        'Worklog.Desktop.exe', 'Worklog.Desktop.dll', 'Worklog.Desktop.deps.json', 'Worklog.Desktop.runtimeconfig.json',
        'worklog.exe', 'worklog.dll', 'worklog.deps.json', 'worklog.runtimeconfig.json',
        'Worklog.Core.dll', 'Microsoft.Data.Sqlite.dll', 'SQLitePCLRaw.core.dll', 'SQLitePCLRaw.provider.winsqlite3.dll',
        'README.md', 'CLI.md', 'SUB2API.md', 'LICENSE-lucide.txt'
    ) | ForEach-Object { (Get-Item -LiteralPath (Join-Path $Destination $_)).FullName }
    Compress-Archive -LiteralPath $files -DestinationPath $zip -Force
    Write-Output "Packaged $zip"
}
