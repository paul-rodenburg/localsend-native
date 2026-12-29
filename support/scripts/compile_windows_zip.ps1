param([ValidateSet('x64', 'ARM64')] [string]$Platform = 'x64')

# UNCOMMENT THESE LINES TO BUILD FROM LATEST COMMIT
# git reset --hard origin/main
# git pull

& support\scripts\publish_windows_app.ps1 -Platform $Platform
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

Compress-Archive -Path "windows/publish/$($Platform.ToLowerInvariant())/*" -DestinationPath "LocalSend-XXX-windows-$(if ($Platform -eq 'x64') { 'x86-64' } else { 'arm-64' }).zip" -Force

Write-Output 'Generated Windows zip!'