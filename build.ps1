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
            $exe = Join-Path $PSScriptRoot "artifacts\LightUninstall-$version-$edition-win-x64.exe"
            Copy-Item -LiteralPath "$stage\$edition\LightUninstall.exe" -Destination $exe -Force
            Get-FileHash -LiteralPath $exe -Algorithm SHA256
        }
    }
} finally {
    Pop-Location
}
