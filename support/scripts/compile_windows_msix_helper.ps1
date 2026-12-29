# Builds the unsigned package that makes the installed app a share target: windows/localsend_msix_helper.msix.

param([ValidateSet('x64', 'ARM64')] [string]$Platform = 'x64')

# The resource map name inside resources.pri must match the Identity Name in AppxManifest.xml,
# otherwise the shell cannot resolve the logos (e.g. blank icon in the Share dialog).
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot\..\..").Path
$content = Join-Path ([IO.Path]::GetTempPath()) ('localsend-msix-' + [guid]::NewGuid().ToString('N'))
Copy-Item "$root\support\build\msix\content" $content -Recurse
try {
    $manifest = "$content\AppxManifest.xml"
    (Get-Content $manifest -Raw).Replace('ProcessorArchitecture="x64"', "ProcessorArchitecture=`"$($Platform.ToLowerInvariant())`"") | Set-Content $manifest -NoNewline -Encoding utf8
    # The tools for x64 also run on ARM64.
    $tools = (Get-ChildItem 'C:\Program Files (x86)\Windows Kits\10\bin\10.*\x64\makepri.exe' | Select-Object -Last 1).DirectoryName
    & "$tools\makepri.exe" new /pr $content /cf "$root\support\build\msix\priconfig.xml" /mn $manifest /of "$content\resources.pri" /o
    if ($LASTEXITCODE -ne 0) { throw 'makepri failed.' }
    & "$tools\makeappx.exe" pack /o /d $content /nv /p "$root\windows\localsend_msix_helper.msix"
    if ($LASTEXITCODE -ne 0) { throw 'makeappx failed.' }
}
finally { Remove-Item $content -Recurse -Force }
