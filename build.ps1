param([ValidateSet('Debug','Release')] [string]$Configuration = 'Release', [switch]$Check, [switch]$Integration, [switch]$Package)
$ErrorActionPreference = 'Stop'

function Publish-LightUninstallPair([string]$Stage, [string]$Artifacts, [string]$Version) {
    if ($Version -notmatch '^[0-9]+(\.[0-9]+){2,3}([-+][a-zA-Z0-9.-]+)?$') {
        throw "Invalid project version: $Version"
    }
    # Never overwrite a running executable. Only expose a dated release once both files match.
    $root = Join-Path $Artifacts $Version
    $stamp = Get-Date -Format 'yyyyMMdd-HHmmss-fff'
    $pending = New-Item -ItemType Directory -Path (Join-Path $root ".pending-$stamp")
    try {
        $checksums = foreach ($edition in 'Lite','Portable') {
            $source = Join-Path $Stage "$edition\LightUninstall.exe"
            $name = "LightUninstall-$Version-$edition-win-x64.exe"
            $target = Join-Path $pending.FullName $name
            if ((Get-Item -LiteralPath $source).Length -eq 0) { throw "Empty binary: $source" }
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
        $stage = Join-Path $PSScriptRoot 'src\LightUninstall\obj\compact'
        $null = New-Item -ItemType Directory -Path $stage -Force
        dotnet run --file tools/CompressSdk.cs -- $output $stage
        if ($LASTEXITCODE) { throw 'SDK compression failed.' }
        foreach ($edition in 'Lite','Portable') {
            $portable = $edition -eq 'Portable'
            $argsForEdition = if ($portable) { '-p:EnableCompressionInSingleFile=true' } else { "-p:CompactSdk=$stage" }
            & $msbuild src\LightUninstall\LightUninstall.csproj -restore -t:Publish -m -nologo -verbosity:minimal `
                "-p:Configuration=$Configuration" -p:RuntimeIdentifier=win-x64 "-p:SelfContained=$portable" `
                -p:PublishSingleFile=true -p:IncludeAllContentForSelfExtract=true -p:EnableMsixTooling=true `
                -p:DebugType=None -p:DebugSymbols=false -p:SatelliteResourceLanguages=zh-Hans `
                "-p:PublishDir=$stage\$edition" $argsForEdition
            if ($LASTEXITCODE) { throw "$edition publish failed." }
        }
        Publish-LightUninstallPair -Stage $stage -Artifacts (Join-Path $PSScriptRoot 'artifacts') -Version $version
    }
} finally {
    Pop-Location
}
