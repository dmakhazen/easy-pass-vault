param([string]$OutputDirectory = '.artifacts/portable/win-x64')

. "$PSScriptRoot/Environment.ps1"
Push-Location $projectRoot
try {
    & $dotnetExe publish src/EasyPassVault.App/EasyPassVault.App.csproj -c Release --no-restore -m:1 -p:DebugType=embedded -o $OutputDirectory
    if ($LASTEXITCODE -ne 0) { throw 'Publish failed.' }

    # The license of the program, the rules for its name and the notices of the libraries go next to the EXE.
    Copy-Item -LiteralPath LICENSE, TRADEMARKS.md, THIRD_PARTY_NOTICES.md -Destination $OutputDirectory
    $keePassLicenses = Join-Path $OutputDirectory 'licenses/KeePassLib'
    $dotnetLicenses = Join-Path $OutputDirectory 'licenses/dotnet'
    New-Item -ItemType Directory -Path $keePassLicenses, $dotnetLicenses -Force | Out-Null
    Copy-Item -LiteralPath vendor/KeePassLib/LICENSE, vendor/KeePassLib/CHANGES.md -Destination $keePassLicenses

    # The fonts are inside the EXE, each one has a license text of its own.
    $fontLicenses = Join-Path $OutputDirectory 'licenses/fonts'
    New-Item -ItemType Directory -Path $fontLicenses -Force | Out-Null
    foreach ($font in Get-ChildItem -LiteralPath src/EasyPassVault.App/Assets/Fonts -Directory) { Copy-Item -LiteralPath "licenses/fonts/OFL-$($font.Name).txt" -Destination $fontLicenses }

    # .NET is inside the EXE. Its texts are taken from the versions that were built in.
    $runtimeVersion = (& $dotnetExe msbuild src/EasyPassVault.App/EasyPassVault.App.csproj -getProperty:BundledNETCoreAppPackageVersion -nologo | Out-String).Trim()
    if ($LASTEXITCODE -ne 0 -or $runtimeVersion -notmatch '^\d+\.\d+\.\d+') { throw 'Could not read the .NET runtime version.' }
    $packages = (Get-Content -Raw -LiteralPath src/EasyPassVault.App/packages.lock.json | ConvertFrom-Json).dependencies.'net10.0-windows7.0'
    $runtimePack = ".nuget/packages/microsoft.netcore.app.runtime.win-x64/$runtimeVersion"
    $aspNetPackage = ".nuget/packages/microsoft.aspnetcore.dataprotection/$($packages.'Microsoft.AspNetCore.DataProtection'.resolved)"
    Copy-Item -LiteralPath "$runtimePack/LICENSE.TXT" -Destination (Join-Path $dotnetLicenses 'LICENSE.txt')
    Copy-Item -LiteralPath "$runtimePack/THIRD-PARTY-NOTICES.TXT" -Destination (Join-Path $dotnetLicenses 'THIRD-PARTY-NOTICES.txt')
    Copy-Item -LiteralPath "$aspNetPackage/THIRD-PARTY-NOTICES.TXT" -Destination (Join-Path $dotnetLicenses 'ASPNETCORE-THIRD-PARTY-NOTICES.txt')
    Copy-Item -LiteralPath (Join-Path (Split-Path -Parent $dotnetExe) 'LICENSE.txt') -Destination (Join-Path $dotnetLicenses 'DOTNET-LIBRARY-LICENSE.txt')

    # GPL 3, section 6: say next to the EXE where the source code of exactly this version is.
    $appVersion = (Select-Xml -Path src/EasyPassVault.App/EasyPassVault.App.csproj -XPath '//Version').Node.InnerText
    $repository = 'https://github.com/dmakhazen/easy-pass-vault'
    @"
Easy Pass Vault $appVersion - source code

Browse:   $repository/tree/v$appVersion
Download: $repository/archive/refs/tags/v$appVersion.zip

It includes the build scripts and the changed copy of KeePassLib (vendor/KeePassLib).

Source code of the unchanged libraries:

ZXing.Net $($packages.'ZXing.Net'.resolved): https://github.com/micjahn/ZXing.Net/tree/v$($packages.'ZXing.Net'.resolved).0
SharpZipLib $($packages.SharpZipLib.resolved): https://github.com/icsharpcode/SharpZipLib/tree/v$($packages.SharpZipLib.resolved)
.NET ${runtimeVersion}: https://github.com/dotnet/dotnet/tree/v$runtimeVersion
"@ | Set-Content -LiteralPath (Join-Path $OutputDirectory 'SOURCE.txt') -Encoding ASCII

    # COPYING.txt with GPL 2 was the only license text here before version 3 was chosen for the program.
    $oldLicense = Join-Path $OutputDirectory 'COPYING.txt'
    if (Test-Path -LiteralPath $oldLicense) { Remove-Item -LiteralPath $oldLicense }

    # Old symbol files from previous local publishes are not needed: symbols are embedded.
    foreach ($symbolName in @('EasyPassVault.Core.pdb', 'KeePassLib.Standard.pdb')) {
        $symbolPath = Join-Path $OutputDirectory $symbolName
        if (Test-Path -LiteralPath $symbolPath) { Remove-Item -LiteralPath $symbolPath }
    }
} finally { Pop-Location }
