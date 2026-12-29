param([ValidateSet('x64', 'ARM64')] [string]$Platform = 'x64')

& support\scripts\compile_windows_msix_helper.ps1 -Platform $Platform
& support\scripts\publish_windows_app.ps1 -Platform $Platform -MsixHelper

Remove-Item "D:\inno" -Force  -Recurse -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path "D:\inno"
Copy-Item -Path "windows\publish\$($Platform.ToLowerInvariant())\*" -Destination "D:\inno" -Recurse
Copy-Item -Path "app\assets\packaging\logo.ico" -Destination "D:\inno"

Remove-Item "D:\inno-result" -Force  -Recurse -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path "D:\inno-result"
iscc "/DPlatform=$Platform" .\support\scripts\compile_windows_exe-inno.iss

Write-Output 'Generated Windows exe installer!'
