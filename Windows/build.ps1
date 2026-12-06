# Builds Tunetag for Windows into Windows\build\Tunetag-<architecture>:
#
#   the tag engine from Prelude\, as TunetagCore.dll, with the Swift runtime beside it
#   a string table for each language, from the Mac and iOS apps' catalogues
#   the WinUI app, self-contained, so the folder runs on a PC with nothing installed
#
# Needs the swift.org toolchain, Visual Studio's C++ build tools for both
# architectures, the .NET SDK and Git (see README.md). Either architecture builds
# on either kind of PC.
param(
    [ValidateSet("arm64", "x64")][string[]]$Architecture = @("arm64", "x64"),
    [ValidateSet("Debug", "Release")][string]$Configuration = "Release",
    # After changing only the app's own files.
    [switch]$SkipEngine,
    [switch]$SkipStrings
)
$ErrorActionPreference = "Stop"

$windows = $PSScriptRoot
$root = Split-Path $windows
$build = Join-Path $windows "build"
$stringsDir = Join-Path $build "strings"
$hostArchitecture = if ($env:PROCESSOR_ARCHITECTURE -eq "ARM64") { "arm64" } else { "x64" }
$zlibVersion = "v1.3.1"

function Invoke-Checked([string]$command, [string[]]$arguments) {
    & $command @arguments
    if ($LASTEXITCODE -ne 0) { throw "$command failed ($LASTEXITCODE)." }
}

if (-not $SkipStrings -and (-not $SkipEngine -or -not (Test-Path $stringsDir))) {
    Write-Host "Converting strings..."
    $catalogues = @(
        (Join-Path $windows "Tunetag\Strings\Windows.xcstrings"),
        (Join-Path $root "App\Mac\Mac.xcstrings"),
        (Join-Path $root "App\Shared\Localizable.xcstrings")
    ) -join ","
    Invoke-Checked "swift" @(
        "run", "--package-path", (Join-Path $windows "StringsTool"), "--scratch-path", (Join-Path $build "swift-tools"),
        "strings-tool", $stringsDir, "app=$catalogues"
    )
}

if (-not $SkipEngine) {
    $swiftRoot = if ($env:SWIFT_ROOT) { $env:SWIFT_ROOT } else { Join-Path $env:LOCALAPPDATA "Programs\Swift" }
    $swiftVersion = (Get-ChildItem (Join-Path $swiftRoot "Runtimes") | Sort-Object Name | Select-Object -Last 1).Name
    $toolchainBin = Split-Path (Get-Command swift).Source

    # TagLib reads compressed ID3v2 frames with zlib, which Windows doesn't have.
    $zlibSource = Join-Path $build "zlib-$zlibVersion"
    if (-not (Test-Path (Join-Path $zlibSource "zlib.h"))) {
        Write-Host "Fetching zlib..."
        Invoke-Checked "git" @(
            "-c", "advice.detachedHead=false", "clone", "--quiet", "--depth", "1", "--branch", $zlibVersion,
            "https://github.com/madler/zlib", $zlibSource
        )
    }
}

foreach ($architecture in $Architecture) {
    $platform = if ($architecture -eq "arm64") { "ARM64" } else { "x64" }
    $triple = if ($architecture -eq "arm64") { "aarch64-unknown-windows-msvc" } else { "x86_64-unknown-windows-msvc" }
    $engine = Join-Path $build "engine\$platform"

    if (-not $SkipEngine) {
        $zlib = Join-Path $build "zlib-$architecture"
        if (-not (Test-Path (Join-Path $zlib "z.lib"))) {
            Write-Host "Building zlib for $architecture..."
            New-Item -ItemType Directory -Force $zlib | Out-Null
            $objects = foreach ($name in "adler32", "crc32", "inffast", "inflate", "inftrees", "zutil") {
                $object = Join-Path $zlib "$name.obj"
                Invoke-Checked (Join-Path $toolchainBin "clang.exe") @(
                    "--target=$triple", "-O2", "-fms-runtime-lib=dll", "-w", "-c", (Join-Path $zlibSource "$name.c"), "-o", $object
                )
                $object
            }
            Invoke-Checked (Join-Path $toolchainBin "llvm-lib.exe") (@("/nologo", "/out:$(Join-Path $zlib 'z.lib')") + $objects)
        }

        Write-Host "Building the engine for $architecture..."
        $scratch = Join-Path $build "swift-$architecture"
        Invoke-Checked "swift" @(
            "build", "--package-path", $root, "--scratch-path", $scratch, "--build-system", "native",
            "-c", "release", "--triple", $triple, "--product", "TunetagCore",
            "-Xcxx", "-I$zlibSource", "-Xcxx", "-DTAGLIB_STATIC", "-Xlinker", "/LIBPATH:$zlib",
            "-Xcc", "-D_ALLOW_COMPILER_AND_STL_VERSION_MISMATCH", "-Xcxx", "-D_ALLOW_COMPILER_AND_STL_VERSION_MISMATCH"
        )
        if (Test-Path $engine) { Remove-Item -Recurse -Force $engine }
        New-Item -ItemType Directory -Force $engine | Out-Null

        # The Swift runtime: installed for this PC's own architecture, a merge module for the other.
        if ($architecture -eq $hostArchitecture) {
            Copy-Item (Join-Path $swiftRoot "Runtimes\$swiftVersion\usr\bin\*.dll") $engine
        } else {
            $module = if ($architecture -eq "arm64") { "rtl.shared.arm64.msm" } else { "rtl.shared.amd64.msm" }
            & (Join-Path $windows "expand-msm.ps1") -Module (Join-Path $swiftRoot "Redistributables\$swiftVersion\$module") -Destination $engine
            Get-ChildItem $engine -Exclude *.dll | Remove-Item -Force
        }
        # The C and C++ runtimes the engine and the Swift runtime need.
        $redistributable = Get-ChildItem "${env:ProgramFiles(x86)}\Microsoft Visual Studio\*\*\VC\Redist\MSVC\*\$architecture\Microsoft.VC*.CRT" -ErrorAction SilentlyContinue |
            Sort-Object FullName | Select-Object -Last 1
        if ($redistributable) { Copy-Item (Join-Path $redistributable.FullName "*.dll") $engine }
        Copy-Item (Join-Path $scratch "$triple\release\TunetagCore.dll") $engine

        # The licenses of what the engine is built from, for the app's attributions.
        $licenses = Join-Path $engine "licenses"
        New-Item -ItemType Directory -Force $licenses | Out-Null
        Copy-Item (Join-Path $scratch "checkouts\CXXTagLib\LICENSE.txt") (Join-Path $licenses "TagLib.txt")
        Copy-Item (Join-Path $zlibSource "LICENSE") (Join-Path $licenses "zlib.txt")
        Set-Content -Encoding utf8 (Join-Path $licenses "Swift.txt") @(
            "The Swift runtime, standard library and Foundation",
            "Copyright (c) Apple Inc. and the Swift project authors",
            "",
            "Licensed under Apache License v2.0 with Runtime Library Exception.",
            "See https://swift.org/LICENSE.txt for license information."
        )
    }

    Write-Host "Building the app for $architecture..."
    $project = Join-Path $windows "Tunetag\Tunetag.csproj"
    Invoke-Checked "dotnet" @("restore", $project, "-r", "win-$architecture", "-p:Platform=$platform", "-nologo", "-v", "q")
    $packages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else { Join-Path $env:USERPROFILE ".nuget\packages" }
    $licenses = Join-Path $build "licenses"
    New-Item -ItemType Directory -Force $licenses | Out-Null
    $appLicenses = @{
        "Windows App SDK" = Get-ChildItem (Join-Path $packages "microsoft.windowsappsdk\*\license.txt") | Sort-Object FullName | Select-Object -Last 1
        "Windows Community Toolkit" = Get-ChildItem (Join-Path $packages "communitytoolkit.winui.ui.controls.datagrid\*\License.md") | Sort-Object FullName | Select-Object -Last 1
        ".NET" = Get-Item (Join-Path (Split-Path (Get-Command dotnet).Source) "LICENSE.txt")
    }
    foreach ($name in $appLicenses.Keys) { Copy-Item $appLicenses[$name].FullName (Join-Path $licenses "$name.txt") }
    Invoke-Checked "dotnet" @(
        "publish", $project, "-c", $Configuration, "-r", "win-$architecture",
        "-p:Platform=$platform", "-o", (Join-Path $build "Tunetag-$architecture"), "-nologo", "-v", "q"
    )
}
Write-Host "Built Tunetag into $build"
