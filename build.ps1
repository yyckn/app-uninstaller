param(
    [ValidateSet('Debug','Release')] [string]$Configuration = 'Release',
    [switch]$Check, [switch]$Integration, [switch]$Package,
    [Alias('LiteOnly')] [switch]$PortableOnly, [switch]$IncludeStandalone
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
            $name = "LightUninstall-$Version-$edition-win-x64$([IO.Path]::GetExtension($source))"
            $target = Join-Path $pending.FullName $name
            $length = (Get-Item -LiteralPath $source).Length
            if ($length -eq 0) { throw "Empty binary: $source" }
            if ($edition -ne 'Standalone' -and $length -ge 10000000) { throw "Portable and Setup must stay below 10 MB ($length bytes)." }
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
        Portable = if ($Check) { 'tests\FrameworkChecks\FrameworkChecks.csproj' } else { 'src\FrameworkApp\LightUninstall.Framework.csproj' }
    }
    if ($IncludeStandalone -and -not $PortableOnly) {
        $projects['Standalone'] = if ($Check) { 'tests\InventoryChecks\InventoryChecks.csproj' } else { 'src\LightUninstall\LightUninstall.csproj' }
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
            Write-Host 'Checking Portable without adjacent DLLs or configuration files'
            Copy-Item -LiteralPath "$bin\InventoryChecks.exe","$bin\LightUninstall.exe" -Destination $isolated
            & "$isolated\InventoryChecks.exe" @testArgs
            if ($LASTEXITCODE) { throw "Portable checks failed ($LASTEXITCODE)." }
        } finally {
            Remove-Item -LiteralPath "$isolated\InventoryChecks.exe","$isolated\LightUninstall.exe" -ErrorAction SilentlyContinue
            if (-not (Get-ChildItem -LiteralPath $isolated -Force)) { Remove-Item -LiteralPath $isolated }
        }
        if ($IncludeStandalone -and -not $PortableOnly) {
            Write-Host 'Checking Standalone'
            & ".\tests\InventoryChecks\bin\$Configuration\net10.0-windows10.0.19041.0\InventoryChecks.exe" @testArgs
            if ($LASTEXITCODE) { throw "Standalone checks failed ($LASTEXITCODE)." }
        }
    }
    if ($Package) {
        $version = ([xml](Get-Content -Raw 'src\Version.props')).Project.PropertyGroup.Version
        $app = (Resolve-Path "src\FrameworkApp\bin\$Configuration\net48\LightUninstall.exe").Path
        if ((Get-Item $app).VersionInfo.ProductVersion -ne $version) { throw 'Portable version mismatch.' }
        $binaries = [ordered]@{ Portable = $app }
        if (-not $PortableOnly) {
            dotnet tool restore
            if ($LASTEXITCODE) { throw 'WiX restore failed.' }
            $stage = Join-Path $PSScriptRoot "src\FrameworkApp\obj\$Configuration\setup"
            $msi = Join-Path $stage 'LightUninstall.msi'
            dotnet tool run wix -- build tools\Setup.wxs -arch x64 -d "Version=$version" -d "AppExe=$app" -o $msi
            if ($LASTEXITCODE) { throw 'MSI build failed.' }
            # Verify the packaged payload without installing on the developer desktop.
            dotnet tool run wix -- msi decompile $msi -x "$stage\verify" -o "$stage\verify.wxs"
            if ($LASTEXITCODE) { throw 'MSI extraction failed.' }
            $msiMetadata = ([xml](Get-Content -Raw -Encoding UTF8 "$stage\verify.wxs")).Wix.Package
            foreach ($directory in 'DesktopFolder','ProgramMenuFolder') {
                $link = $msiMetadata.SelectSingleNode("//*[local-name()='Shortcut' and @Directory='$directory']")
                if ($link.Target -ne '[#LightUninstallExe]' -or $link.Icon -ne 'LightUninstall.ico' -or
                    $link.WorkingDirectory -ne 'INSTALLFOLDER' -or $link.Name -ne $msiMetadata.Name) {
                    throw "Missing or invalid MSI shortcut in $directory."
                }
            }
            $basicUI = $msiMetadata.SelectSingleNode("//*[local-name()='Property' and @Id='LIMITUI' and @Value='1']")
            if ($msiMetadata.Version -ne $version -or $msiMetadata.Scope -ne 'perUser' -or
                -not $basicUI -or
                (Get-FileHash "$stage\verify\File\LightUninstallExe").Hash -ne (Get-FileHash $app).Hash -or
                (Get-FileHash "$stage\verify\Icon\LightUninstall.ico").Hash -ne (Get-FileHash 'src\LightUninstall.ico').Hash) {
                throw 'MSI version, scope, icon or payload mismatch.'
            }
            $binaries['Setup'] = $msi
        }
        if ($IncludeStandalone -and -not $PortableOnly) {
            $stage = Join-Path $PSScriptRoot "src\LightUninstall\obj\compact\$Configuration\Standalone"
            & $msbuild src\LightUninstall\LightUninstall.csproj -restore -t:Publish -m -nologo -verbosity:minimal `
                "-p:Configuration=$Configuration" -p:RuntimeIdentifier=win-x64 -p:SelfContained=true `
                -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -p:EnableMsixTooling=true `
                -p:DebugType=None -p:DebugSymbols=false -p:SatelliteResourceLanguages=zh-Hans `
                "-p:PublishDir=$stage" -p:EnableCompressionInSingleFile=true
            if ($LASTEXITCODE) { throw 'Standalone publish failed.' }
            $binaries['Standalone'] = Join-Path $stage 'LightUninstall.exe'
        }
        Publish-LightUninstall -Binaries $binaries -Artifacts (Join-Path $PSScriptRoot 'artifacts') -Version $version
    }
} finally {
    Pop-Location
}
