# Builds MultiRbx, zips it and writes the update manifest into dist\.
#   .\release.ps1                  build + package only
#   .\release.ps1 -Publish         also upload to the GitHub release (needs the gh CLI, logged in)
# Bump the version by adding a new "## x.y.z" block at the top of changelog.txt first.
param([switch]$Publish, [string]$Repo = "", [string]$ZipBase = "")
$ErrorActionPreference = "Stop"
$root = $PSScriptRoot
$lines = Get-Content "$root\changelog.txt" -Encoding UTF8
$ver = ($lines | Where-Object { $_ -like "## *" } | Select-Object -First 1).Substring(3).Trim()
$notes = @(); $seen = $false
foreach ($l in $lines) { if ($l -like "## *") { if ($seen) { break } $seen = $true; continue } if ($l.Trim()) { $notes += $l.Trim() } }

& "$root\build.ps1"
$dist = "$root\dist"; New-Item -ItemType Directory -Force $dist | Out-Null
$zip = "$dist\MultiRbx-$ver.zip"; if (Test-Path $zip) { Remove-Item $zip }
$files = "MultiRbx.exe","Microsoft.Web.WebView2.Core.dll","Microsoft.Web.WebView2.WinForms.dll","WebView2Loader.dll" | ForEach-Object { "$root\$_" }
Compress-Archive -Path $files -DestinationPath $zip
$sha = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLower()

if (-not $ZipBase) { if ($Repo) { $ZipBase = "https://github.com/$Repo/releases/download/v$ver" } else { $ZipBase = ([Uri]$dist).AbsoluteUri } }
$manifest = [ordered]@{ version = $ver; zip = "$ZipBase/MultiRbx-$ver.zip"; sha256 = $sha; notes = $notes } | ConvertTo-Json
[IO.File]::WriteAllText("$dist\latest.json", $manifest, (New-Object Text.UTF8Encoding $false))
Write-Host "Built $ver -> $zip"

if ($Publish) {
  if (-not $Repo) { throw "-Publish needs -Repo owner/name" }
  gh release create "v$ver" $zip "$dist\latest.json" --repo $Repo --title "MultiRbx $ver" --notes ($notes -join "`n")
}
