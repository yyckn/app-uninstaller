param(
    [ValidateSet('Debug','Release')] [string]$Configuration = 'Release',
    [switch]$Check, [switch]$Integration, [switch]$Package, [switch]$LiteOnly
)
$ErrorActionPreference = 'Stop'

function Publish-LightUninstall([System.Collections.IDictionary]$Binaries, [string]$Artifacts, [string]$Version) {
    if ($Version -notmatch '^[0-9]+(\.[0-9]+){2,3}([-+][a-zA-Z0-9.-]+)?$') {
        throw "Invalid project version: $Version"
    }
    # Never overwrite a running executable. Expose the release only after all copies match.
    $root = Join-Path $Artifacts $Version
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
    $pending = New-Item -ItemType Directory -Path (Join-Path $root ".pending-$stamp")
    try {
        $checksums = foreach ($edition in $Binaries.Keys) {
            $source = $Binaries[$edition]
            $name = "LightUninstall-$Version-$edition-win-x64.exe"
            $target = Join-Path $pending.FullName $name
            $length = (Get-Item -LiteralPath $source).Length
            if ($length -eq 0) { throw "Empty binary: $source" }
            if ($edition -eq 'Lite' -and $length -ge 10000000) { throw "Lite must stay below 10 MB ($length bytes)." }
            $hash = (Get-FileHash -LiteralPath $source -Algorithm SHA256).Hash
            Copy-Item -LiteralPath $source -Destination $target
            if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $hash) {
                throw "SHA256 mismatch: $name"
            }
            "$hash  $name"
        }
        Set-Content -LiteralPath (Join-Path $pending.FullName 'SHA256SUMS.txt') -Value $checksums -Encoding ASCII
        $release = Rename-Item -LiteralPath $pending.FullName -NewName $stamp -PassThru
    } catch {
        Write-Warning "Incomplete release in $($pending.FullName). Existing releases are unchanged."
        throw
    }
    Write-Host "Release directory: $($release.FullName)"
    $checksums
}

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
    $projects = [ordered]@{
        Lite = if ($Check) { 'tests\FrameworkChecks\FrameworkChecks.csproj' } else { 'src\FrameworkApp\LightUninstall.Framework.csproj' }
    }
    if (-not $LiteOnly) {
        $projects['Portable'] = if ($Check) { 'tests\InventoryChecks\InventoryChecks.csproj' } else { 'src\LightUninstall\LightUninstall.csproj' }
    }
    foreach ($edition in $projects.Keys) {
        Write-Host "Building $edition"
        $project = $projects[$edition]
        & $msbuild $project -restore -m -nologo -verbosity:minimal "-p:Configuration=$Configuration" -p:Platform=AnyCPU
        if ($LASTEXITCODE) { throw "$edition build failed ($LASTEXITCODE)." }
    }
    if ($Check) {
        $testArgs = @('--live')
        if ($Integration) { $testArgs += '--integration' }
        # A missing embedded dependency would be masked by the DLLs in the build directory.
        $isolated = Join-Path ([IO.Path]::GetTempPath()) ("LightUninstallChecks-" + [guid]::NewGuid().ToString('N'))
        $null = New-Item -ItemType Directory -Path $isolated
        $bin = "tests\FrameworkChecks\bin\$Configuration\net48"
        try {
            Write-Host 'Checking Lite without adjacent DLLs or configuration files'
            Copy-Item -LiteralPath "$bin\InventoryChecks.exe","$bin\LightUninstall.exe" -Destination $isolated
            & "$isolated\InventoryChecks.exe" @testArgs
            if ($LASTEXITCODE) { throw "Lite checks failed ($LASTEXITCODE)." }
        } finally {
            Remove-Item -LiteralPath "$isolated\InventoryChecks.exe","$isolated\LightUninstall.exe" -ErrorAction SilentlyContinue
            if (-not (Get-ChildItem -LiteralPath $isolated -Force)) { Remove-Item -LiteralPath $isolated }
        }
        if (-not $LiteOnly) {
            Write-Host 'Checking Portable'
            & ".\tests\InventoryChecks\bin\$Configuration\net10.0-windows10.0.19041.0\InventoryChecks.exe" @testArgs
            if ($LASTEXITCODE) { throw "Portable checks failed ($LASTEXITCODE)." }
        }
    }
    if ($Package) {
        $version = ([xml](Get-Content -Raw 'src\Version.props')).Project.PropertyGroup.Version
        $binaries = [ordered]@{ Lite = "src\FrameworkApp\bin\$Configuration\net48\LightUninstall.exe" }
        if (-not $LiteOnly) {
            $stage = Join-Path $PSScriptRoot "src\LightUninstall\obj\compact\$Configuration\Portable"
            & $msbuild src\LightUninstall\LightUninstall.csproj -restore -t:Publish -m -nologo -verbosity:minimal `
                "-p:Configuration=$Configuration" -p:RuntimeIdentifier=win-x64 -p:SelfContained=true `
                -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -p:EnableMsixTooling=true `
                -p:DebugType=None -p:DebugSymbols=false -p:SatelliteResourceLanguages=zh-Hans `
                "-p:PublishDir=$stage" -p:EnableCompressionInSingleFile=true
            if ($LASTEXITCODE) { throw 'Portable publish failed.' }
            $binaries['Portable'] = Join-Path $stage 'LightUninstall.exe'
        }
        Publish-LightUninstall -Binaries $binaries -Artifacts (Join-Path $PSScriptRoot 'artifacts') -Version $version
    }
} finally {
    Pop-Location
}
