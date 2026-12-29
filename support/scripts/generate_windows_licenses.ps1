# Collects the licenses of everything the native Windows app is distributed with.
# Run it after changing the dependencies of bridge or windows/LocalSend. Needs a restored project.

$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot\..\.."
$sections = [System.Collections.Generic.SortedDictionary[string, string]]::new([StringComparer]::OrdinalIgnoreCase)
$noFile = @()

function Read-Licenses($folder) {
    $files = Get-ChildItem $folder -File | Where-Object Name -Match '^(licen[sc]e|copying|copyright|notice|unlicense|third)' | Sort-Object Name
    ($files | ForEach-Object { (Get-Content $_ -Raw -Encoding utf8).Trim() }) -join "`n`n"
}

# Rust
$metadata = cargo metadata --format-version 1 --locked --filter-platform x86_64-pc-windows-msvc --manifest-path "$root\Cargo.toml" | ConvertFrom-Json -AsHashtable
$packages = @{}; $metadata.packages | ForEach-Object { $packages["$($_.name) $($_.version)"] = $_ }
# Only what ends up in the library. The metadata cannot tell, since it merges the features used by the whole workspace.
$tree = cargo tree --locked --package localsend-bridge --target x86_64-pc-windows-msvc --edges normal,no-proc-macro --prefix none --format '{p}' --manifest-path "$root\Cargo.toml"
foreach ($name in $tree | ForEach-Object { $_ -replace '^(\S+) v(\S+).*', '$1 $2' } | Sort-Object -Unique) {
    $package = $packages[$name]
    if ($null -eq $package.source) { continue }
    $text = Read-Licenses (Split-Path $package.manifest_path)
    if (-not $text) { $noFile += $package.name }
    $header = "License: $($package.license)`n$($package.repository)".Trim()
    $sections["$($package.name) $($package.version)"] = "$header`n`n$text".Trim()
}

# NuGet
$assets = Get-Content "$root\windows\LocalSend\obj\project.assets.json" -Raw | ConvertFrom-Json -AsHashtable
$cache = @($assets.packageFolders.Keys)[0]
$runtimes = $assets.project.frameworks.Values.downloadDependencies | Where-Object name -Match 'Runtime\.win-|Windows\.SDK\.NET\.Ref' |
    ForEach-Object { "$($_.name)/$($_.version.Trim('[', ']').Split(',')[0])" }
foreach ($library in @($assets.libraries.Keys | Where-Object { $assets.libraries[$_].type -eq 'package' }) + @($runtimes)) {
    $folder = Join-Path $cache $library.ToLowerInvariant()
    if ($library -match 'BuildTools|AspNetCore' -or -not (Test-Path $folder)) { continue }
    $text = Read-Licenses $folder
    if (-not $text) {
        # The package itself still names its license.
        $noFile += $library
        $about = ([xml](Get-Content "$folder\*.nuspec" -Raw -Encoding utf8)).package.metadata
        $text = (@("License: $($about.license.InnerText)", $about.projectUrl, $about.copyright, "Authors: $($about.authors)") | Where-Object { $_ }) -join "`n"
    }
    $sections[$library.Replace('/', ' ')] = $text
}

$apache = (Get-Content "$root\LICENSE" -Raw).Trim()

# A form feed separates the sections, the first line is the title.
$all = @("LocalSend`n$apache") + @($sections.GetEnumerator() | ForEach-Object { "$($_.Key)`n$($_.Value)" })
[IO.File]::WriteAllText("$root\windows\LocalSend\Assets\Licenses.txt", (($all -join "`n`f`n") -replace "`r`n?", "`n") + "`n")
"$($all.Count) licenses written. Without a license file: $($noFile -join ', ')"
