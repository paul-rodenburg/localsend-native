# Builds the native Windows app (windows/) into windows/publish/<platform>, the folder that is zipped or put into the installer.
# -MsixHelper adds the package that makes the app a share target. Only for the installer: it needs a fixed folder and a signature.

param(
    [ValidateSet('x64', 'ARM64')] [string]$Platform = 'x64',
    # Instead of the one in windows/Directory.Build.props.
    [string]$Version,
    [switch]$MsixHelper
)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot\..\..").Path
$output = "$root\windows\publish\$($Platform.ToLowerInvariant())"

if (Test-Path $output) { Remove-Item $output -Recurse -Force }
$options = if ($Version) { "-p:Version=$Version" }
dotnet publish "$root\windows\LocalSend\LocalSend.csproj" -c Release -p:Platform=$Platform -p:DebugType=none $options -o $output
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if ($MsixHelper) {
    Copy-Item "$root\windows\localsend_msix_helper.msix", "$root\windows\localsend_app.exe.manifest" $output
}
Write-Output "Published to $output"
