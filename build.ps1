# Builds the native Windows app (windows/) for x64 and ARM64 and packages it with Velopack into releases\<version>\.
# These are the files of a GitHub release, from which installed apps update themselves. See "Windows" in README.md.

param(
    [ValidatePattern('^\d+\.\d+\.\d+$')]
    [string]$Version,
    # ARM64 comes first, since it needs clang and the C++ build tools for ARM64, which not every PC has.
    [ValidateSet('x64', 'ARM64')]
    [string[]]$Platform = @('x64', 'ARM64'),
    [switch]$SkipInstaller
)

$ErrorActionPreference = 'Stop'
$Root = $PSScriptRoot
$Artifacts = Join-Path $Root 'artifacts'
$Releases = Join-Path $Root 'releases'
$Stage = Join-Path $Artifacts ('vpk-' + [guid]::NewGuid().ToString('N'))

# Use the same platform-specific notes as the app and macOS release tooling.
$History = Get-Content -LiteralPath (Join-Path $Root 'versions.md') -Raw -Encoding UTF8
$Headings = [regex]::Matches($History, '(?m)^##[ \t]+(\d+\.\d+(?:\.\d+)?)[ \t]*\r?$')
if (!$Headings.Count) { throw 'No version heading in versions.md.' }
$Entries = @{}
foreach ($Heading in $Headings) {
    $Key = $Heading.Groups[1].Value
    $PackageVersion = if ($Key.Split('.').Count -eq 2) { "$Key.0" } else { $Key }
    if ($Entries.ContainsKey($PackageVersion)) { throw "Duplicate release notes for $Key." }
    $Entries[$PackageVersion] = $Key
}
if (!$Version) {
    $Version = ([xml](Get-Content -LiteralPath (Join-Path $Root 'windows\Directory.Build.props') -Raw)).Project.PropertyGroup.Version
    if ($Entries[$Version] -ne $Headings[0].Groups[1].Value) { throw 'Windows version differs from versions.md.' }
}
if (!$Entries[$Version]) { throw "Missing release notes for $Version in versions.md." }
$Release = Join-Path $Releases $Version
$NotesName = "LocalSend-$Version-notes.md"
$Notes = Join-Path $Stage $NotesName

foreach ($Directory in @($Artifacts, (Join-Path $Root 'windows\publish'), $Releases, $Release)) {
    if ((Test-Path -LiteralPath $Directory) -and
        ((Get-Item -LiteralPath $Directory -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Refusing to build in a linked directory: $Directory"
    }
}
if ((Test-Path -LiteralPath $Release) -and !(Get-Item -LiteralPath $Release -Force).PSIsContainer) { throw "Not a directory: $Release" }

Push-Location -LiteralPath $Root
try {
    $NotesText = (cargo run --quiet --locked -p localsend-bridge --bin localsend-tools -- notes $Entries[$Version] Windows) -join "`n"
    if ($LASTEXITCODE -ne 0 -or !$NotesText) { throw 'Could not extract Windows release notes.' }
    dotnet tool restore
    if ($LASTEXITCODE -ne 0) { throw 'Velopack tool restore failed.' }

    New-Item -ItemType Directory -Force -Path $Releases, $Stage | Out-Null
    [IO.File]::WriteAllText($Notes, $NotesText, [Text.UTF8Encoding]::new($false))
    $Packages = [ordered]@{}

    foreach ($Architecture in $Platform | Sort-Object -Unique) {
        & (Join-Path $Root 'support\scripts\publish_windows_app.ps1') -Platform $Architecture -Version $Version
        if ($LASTEXITCODE -ne 0) { throw "Publishing for $Architecture failed." }
        $Name = $Architecture.ToLowerInvariant()
        $Publish = Join-Path $Root "windows\publish\$Name"
        $RequiredFiles = @(
            'localsend_app.exe', 'localsend_app.dll', 'LocalSend.Core.dll', 'localsend_bridge.dll', 'localsend_app.runtimeconfig.json',
            'coreclr.dll', 'Microsoft.ui.xaml.dll', 'Microsoft.WindowsAppRuntime.dll', 'Velopack.dll', 'Markdig.dll',
            'resources.pri', 'App.xbf', 'Assets\logo.ico', 'Assets\logo-512-white.png', 'zxing.dll', 'Assets\Licenses.txt'
        )
        foreach ($File in $RequiredFiles) {
            if (!(Test-Path -LiteralPath (Join-Path $Publish $File) -PathType Leaf)) { throw "$File is missing from the published app." }
        }
        # A file for another processor would only fail on the PC of a user.
        $Machine = if ($Name -eq 'arm64') { 0xAA64 } else { 0x8664 }
        foreach ($File in 'localsend_app.exe', 'localsend_bridge.dll', 'coreclr.dll', 'Microsoft.ui.xaml.dll') {
            $Bytes = [IO.File]::ReadAllBytes((Join-Path $Publish $File))
            if ([BitConverter]::ToUInt16($Bytes, [BitConverter]::ToInt32($Bytes, 0x3C) + 4) -ne $Machine) { throw "$File is not for $Architecture." }
        }

        $Publisher = (Get-Item -LiteralPath (Join-Path $Publish 'localsend_app.exe')).VersionInfo.CompanyName
        if (!$Publisher) { throw 'The Windows app is missing its publisher.' }

        # Keep the application ID and the channels the same in every release, also in ReleaseSource.cs.
        $Channel = if ($Name -eq 'arm64') { 'win-arm64' } else { 'win' }
        $PackOptions = @(
            '--packId', 'LocalSend', '--packVersion', $Version, '--packDir', $Publish,
            '--packTitle', 'LocalSend', '--packAuthors', $Publisher, '--mainExe', 'localsend_app.exe',
            '--icon', (Join-Path $Publish 'Assets\logo.ico'), '--runtime', "win-$Name",
            '--channel', $Channel, '--outputDir', $Stage, '--releaseNotes', $Notes
        )
        if ($SkipInstaller) { $PackOptions += '--noInst' }
        if ($env:LOCALSEND_SIGN_SHA1) {
            if ($env:LOCALSEND_SIGN_SHA1 -notmatch '^[0-9A-Fa-f]{40}$') { throw 'Expected the thumbprint of a signing certificate.' }
            $PackOptions += @('--signParams', "/sha1 $env:LOCALSEND_SIGN_SHA1 /fd SHA256 /tr http://timestamp.digicert.com /td SHA256")
        }
        dotnet tool run vpk -- pack @PackOptions
        if ($LASTEXITCODE -ne 0) { throw 'Velopack packaging failed.' }

        $Package = if ($Channel -eq 'win') { "LocalSend-$Version-full.nupkg" } else { "LocalSend-$Version-$Channel-full.nupkg" }
        $Feed = "releases.$Channel.json"
        $Assets = [ordered]@{ "LocalSend-$Channel-Portable.zip" = "LocalSend-$Version-Portable-$Name.zip" }
        if (!$SkipInstaller) {
            $Assets["LocalSend-$Channel-Setup.exe"] = "LocalSend-$Version-Setup-$Name.exe"
            $Assets[$Package] = $Package
            $Assets[$Feed] = $Feed
        }
        foreach ($Asset in $Assets.Keys) {
            if ((Get-Item -LiteralPath (Join-Path $Stage $Asset)).Length -eq 0) { throw "Empty package: $Asset" }
            $Packages[$Asset] = $Assets[$Asset]
        }
        $Entry = (Get-Content -Raw -LiteralPath (Join-Path $Stage $Feed) | ConvertFrom-Json).Assets |
            Where-Object { $_.FileName -eq $Package -and $_.Version -eq $Version }
        if (!$Entry -or $Entry.SHA256 -ne (Get-FileHash -LiteralPath (Join-Path $Stage $Package)).Hash) {
            throw 'The update feed does not match the package.'
        }
        if (!$Entry.NotesMarkdown -or $Entry.NotesMarkdown.Trim().Replace("`r", '') -cne $NotesText.Trim().Replace("`r", '')) {
            throw 'The update feed does not contain the release notes.'
        }
    }
    if (!$SkipInstaller) { $Packages[$NotesName] = $NotesName }

    # The previous packages of this version stay available until the new ones are complete.
    if (Test-Path -LiteralPath $Release) { Remove-Item -LiteralPath $Release -Force -Recurse }
    New-Item -ItemType Directory -Path $Release | Out-Null
    foreach ($Asset in $Packages.Keys) {
        $Destination = Join-Path $Release $Packages[$Asset]
        Move-Item -LiteralPath (Join-Path $Stage $Asset) -Destination $Destination
        Write-Host "Release asset: $Destination"
    }
}
finally {
    if (Test-Path -LiteralPath $Stage) { Remove-Item -LiteralPath $Stage -Force -Recurse }
    Pop-Location
}
