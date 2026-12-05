$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$csc = Join-Path $env:windir 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path -LiteralPath $csc)) { throw 'Windows .NET Framework compiler not available' }

# Copy WebView2 bridge binaries alongside StudyLeaf.exe
Copy-Item "$PSScriptRoot\lib\Microsoft.Web.WebView2.Core.dll" $PSScriptRoot -Force
Copy-Item "$PSScriptRoot\lib\Microsoft.Web.WebView2.WinForms.dll" $PSScriptRoot -Force
Copy-Item "$PSScriptRoot\lib\WebView2Loader.dll" $PSScriptRoot -Force

& $csc /nologo /utf8output /codepage:65001 /target:winexe /platform:x64 `
 /win32manifest:StudyLeaf.manifest `
 /win32icon:StudyLeaf.ico `
 /out:StudyLeaf.exe `
 /r:System.Windows.Forms.dll `
 /r:System.Drawing.dll `
 /r:System.Web.Extensions.dll `
 /r:System.Net.Http.dll `
 /r:System.Security.dll `
 /r:Microsoft.Web.WebView2.Core.dll `
 /r:Microsoft.Web.WebView2.WinForms.dll `
 Core.cs ChapterBook.cs CaptureHotkey.cs Appearance.cs CaptureNative.cs FloatingBall.cs HostApp.cs
exit $LASTEXITCODE
