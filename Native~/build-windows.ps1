$ErrorActionPreference = "Stop"

$sourceDirectory = Join-Path $PSScriptRoot "windows"
$buildDirectory = Join-Path $sourceDirectory "build"
$pluginDirectory = Join-Path $PSScriptRoot "../Plugins/Windows"

cmake -S $sourceDirectory -B $buildDirectory `
    -G "Visual Studio 18 2026" -A x64

if ($LASTEXITCODE -ne 0) {
    throw "CMake configuration failed."
}

cmake --build $buildDirectory --config Release

if ($LASTEXITCODE -ne 0) {
    throw "Build failed."
}

$dllPath = Join-Path $buildDirectory "Release/LiboothNative.dll"

New-Item -ItemType Directory -Path $pluginDirectory -Force | Out-Null
Copy-Item -LiteralPath $dllPath -Destination $pluginDirectory -Force

Write-Host "Copied LiboothNative.dll to $pluginDirectory"
