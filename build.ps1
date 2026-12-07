$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$wpf = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\WPF"
# built-in Wrapped music (made by gen-music.py) is embedded as music/<name>; spaces become _ in the resource name
$musicRes = Get-ChildItem "$PSScriptRoot\bundled-music\*.mp3" | ForEach-Object { '/resource:"' + $_.FullName + '",music/' + $_.Name.Replace(" ", "_") }
& $csc /nologo /target:winexe /platform:x64 /out:"$PSScriptRoot\MultiRbx.exe" `
  /win32icon:"$PSScriptRoot\logo.ico" /resource:"$PSScriptRoot\logo.png,logo.png" /resource:"$PSScriptRoot\changelog.txt,changelog.txt" $musicRes `
  /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Security.dll /r:System.Web.Extensions.dll /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll /r:"$wpf\PresentationCore.dll" /r:"$wpf\WindowsBase.dll" `
  /r:"$PSScriptRoot\Microsoft.Web.WebView2.Core.dll" /r:"$PSScriptRoot\Microsoft.Web.WebView2.WinForms.dll" `
  "$PSScriptRoot\MultiRbx.cs" "$PSScriptRoot\Controls.cs" "$PSScriptRoot\Updater.cs" "$PSScriptRoot\Tray.cs" "$PSScriptRoot\WhatsNew.cs" "$PSScriptRoot\Tutorial.cs" "$PSScriptRoot\Codes.cs" "$PSScriptRoot\CodesNet.cs" "$PSScriptRoot\OverlayLogic.cs" "$PSScriptRoot\Overlay.cs" "$PSScriptRoot\OverlayPanel.cs" "$PSScriptRoot\OverlayTimer.cs"
