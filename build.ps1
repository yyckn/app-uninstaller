param([ValidateSet('Debug','Release')] [string]$Configuration = 'Release', [switch]$Check, [switch]$Integration, [switch]$Package)
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    if (-not (Test-Path 'vendor\BCU\source\UninstallTools\UninstallTools.csproj')) {
        git submodule update --init --depth 1 -- vendor/BCU
        if ($LASTEXITCODE) { throw 'BCU checkout failed.' }
    }
    # ResolveComReference needs the desktop edition of MSBuild.
    $locator = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Microsoft Visual Studio\Installer\vswhere.exe'
    $msbuild = & $locator -latest -products * -requires Microsoft.Component.MSBuild -find 'MSBuild\Current\Bin\MSBuild.exe' | Select-Object -First 1
    if (-not $msbuild) { throw 'Install Visual Studio with .NET desktop development.' }
    if ($Integration) { $Check = $true }
    $project = if ($Check) { 'tests\InventoryChecks\InventoryChecks.csproj' } else { 'src\LightUninstall\LightUninstall.csproj' }
    & $msbuild $project -restore -m -nologo -verbosity:minimal "-p:Configuration=$Configuration" -p:Platform=AnyCPU
    if ($LASTEXITCODE) { throw "MSBuild failed ($LASTEXITCODE)." }
    if ($Check) {
        $testArgs = @('--live')
        if ($Integration) { $testArgs += '--integration' }
        & ".\tests\InventoryChecks\bin\$Configuration\net10.0-windows10.0.19041.0\InventoryChecks.exe" @testArgs
        if ($LASTEXITCODE) { throw "Inventory checks failed ($LASTEXITCODE)." }
    }
    if ($Package) {
        $output = Join-Path $PSScriptRoot "src\LightUninstall\bin\$Configuration\net10.0-windows10.0.19041.0"
        $version = ([xml](Get-Content -Raw 'src\LightUninstall\LightUninstall.csproj')).Project.PropertyGroup.Version
        $null = New-Item -ItemType Directory -Path 'artifacts' -Force
        $zip = Join-Path $PSScriptRoot "artifacts\LightUninstall-$version-win-x64.zip"
        Compress-Archive -Path "$output\*" -DestinationPath $zip -Force
        Get-FileHash -LiteralPath $zip -Algorithm SHA256
    }
} finally {
    Pop-Location
}
