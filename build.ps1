param(
    [switch]$Portable,
    [ValidatePattern('^10\.0\.\d+$')]
    [string]$RuntimePatch = '10.0.16'
)
$ErrorActionPreference='Stop'
Push-Location $PSScriptRoot
try {
    dotnet run --project tests -c Release
    if ($LASTEXITCODE -ne 0) { throw 'Regression checks failed' }
    if ($Portable) {
        $out = 'artifacts\win-x64'
        dotnet publish src -c Release -r win-x64 --self-contained true "-p:PortablePatch=$RuntimePatch" -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -o $out
    } else {
        $out = 'Play'
        dotnet publish src -c Release -r win-x64 -p:SelfContained=false -p:PublishSelfContained=false -p:PublishSingleFile=true -p:DebugType=None -o $out
    }
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed. Close any running copy from the chosen output folder.' }
    Copy-Item -LiteralPath 'README.md','LICENSE' -Destination $out -Force
    $notices = Join-Path $out 'licenses'
    New-Item -ItemType Directory -Force -Path $notices | Out-Null
    Copy-Item -Path 'licenses\*.txt' -Destination $notices -Force
    New-Item -ItemType Directory -Force -Path "$out\docs" | Out-Null
    Copy-Item -Path 'docs\*.png' -Destination "$out\docs" -Force
    if ($Portable) {
        $assets = Get-Content -LiteralPath 'src\obj\project.assets.json' -Raw | ConvertFrom-Json
        $packages = $assets.project.restore.packagesPath
        $core = Join-Path $packages "microsoft.netcore.app.runtime.win-x64\$RuntimePatch"
        $desktop = Join-Path $packages "microsoft.windowsdesktop.app.runtime.win-x64\$RuntimePatch"
        Copy-Item -LiteralPath "$core\LICENSE.TXT" -Destination "$notices\dotnet-runtime.txt" -Force
        Copy-Item -LiteralPath "$desktop\LICENSE" -Destination "$notices\dotnet-desktop.txt" -Force
        Copy-Item -LiteralPath "$core\THIRD-PARTY-NOTICES.TXT" -Destination $notices -Force
    }
    Write-Output "Built $out\ChaosLens.exe"
} finally {
    Pop-Location
}
