$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$wpf = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF"
# built-in Wrapped music (made by gen-music.py) is embedded as music/<name>; spaces become _ in the resource name
$musicRes = Get-ChildItem "$PSScriptRoot\bundled-music\*.mp3" | ForEach-Object { '/resource:"' + $_.FullName + '",music/' + $_.Name.Replace(" ", "_") }
# file details (company, product, version) so the exe is not a blank, unnamed program; the version comes from the top of changelog.txt
$ver = (Select-String -Path "$PSScriptRoot\changelog.txt" -Pattern '^## (\d+\.\d+\.\d+)' | Select-Object -First 1).Matches[0].Groups[1].Value
$info = Join-Path $env:TEMP "MultiRbx.AssemblyInfo.cs"
@"
using System.Reflection;
[assembly: AssemblyTitle("MultiRbx")]
[assembly: AssemblyDescription("Roblox multi-instance launcher and account manager")]
[assembly: AssemblyCompany("buzzeebee")]
[assembly: AssemblyProduct("MultiRbx")]
[assembly: AssemblyCopyright("Copyright 2026 buzzeebee")]
[assembly: AssemblyVersion("$ver.0")]
[assembly: AssemblyFileVersion("$ver.0")]
"@ | Set-Content -Path $info -Encoding UTF8
& $csc /nologo /target:winexe /platform:x64 /out:"$PSScriptRoot\MultiRbx.exe" `
  /win32icon:"$PSScriptRoot\logo.ico" /win32manifest:"$PSScriptRoot\MultiRbx.manifest" "$info" /resource:"$PSScriptRoot\logo.png,logo.png" /resource:"$PSScriptRoot\changelog.txt,changelog.txt" $musicRes `
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Security.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:"$wpf\PresentationCore.dll" /r:"$wpf\WindowsBase.dll" `
  /r:"$PSScriptRoot\Microsoft.Web.WebView2.Core.dll" /r:"$PSScriptRoot\Microsoft.Web.WebView2.WinForms.dll" `
  "$PSScriptRoot\MultiRbx.cs" "$PSScriptRoot\Controls.cs" "$PSScriptRoot\Updater.cs" "$PSScriptRoot\Tray.cs" "$PSScriptRoot\WhatsNew.cs" "$PSScriptRoot\Tutorial.cs" "$PSScriptRoot\Codes.cs" "$PSScriptRoot\CodesNet.cs" "$PSScriptRoot\OverlayLogic.cs" "$PSScriptRoot\Overlay.cs" "$PSScriptRoot\OverlayPanel.cs" "$PSScriptRoot\OverlayTimer.cs"
