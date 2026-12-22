param([switch]$Test)
$ErrorActionPreference = 'Stop'
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $csc)) { throw '找不到 Windows .NET Framework C# 编译器。' }
$outDir = Join-Path $PSScriptRoot 'dist'
$null = New-Item -ItemType Directory -Path $outDir -Force
$icon = Join-Path $outDir 'Nice Desktop.ico'
& (Join-Path $PSScriptRoot 'tools\New-Icon.ps1') -Path $icon
$appExe = Join-Path $outDir 'Nice Desktop.exe'
$setupExe = Join-Path $outDir 'Nice Desktop-Setup.exe'
$common = 'Storage.cs','Onboarding.cs','Windows.cs','Ui.cs','Motion.cs','Studio.cs','Popup.cs','Bloom.cs','Library.cs','LibraryView.cs','CategoryStrip.cs','Material.cs','Launcher.cs','ShellMenu.cs','CatalogWatch.cs','Dialogs.cs','IconGrid.cs','Dock.cs','FolderFan.cs','Program.cs','SystemIconsCatalog.cs','DesktopActions.cs','Recycle.cs' | ForEach-Object { Join-Path $PSScriptRoot ('src\' + $_) }
$common += 'src\Running.cs','src\WindowMotion.cs','src\QuickControls.cs','src\WifiPanel.cs','src\Devices.cs','src\Taskbar.cs','src\DockStatus.cs' | ForEach-Object { Join-Path $PSScriptRoot $_ }
$meta = Join-Path $PSScriptRoot 'src\Version.cs'
$options = '/nologo','/optimize+','/unsafe+','/warn:4','/codepage:65001','/r:Accessibility.dll','/r:System.Drawing.dll','/r:System.Windows.Forms.dll','/r:System.Runtime.Serialization.dll','/r:System.Xml.dll','/r:Microsoft.CSharp.dll'
$manifest = Join-Path $PSScriptRoot 'src\NiceDesktop.manifest'
$options += "/resource:$outDir\Nice Desktop.png,DeskHarbor.Brand.png"
$wpf = Join-Path (Split-Path $csc) 'WPF'
$options += "/r:$wpf\UIAutomationClient.dll","/r:$wpf\UIAutomationTypes.dll","/r:$wpf\WindowsBase.dll"
$options += '/r:System.Management.dll','/r:System.Runtime.dll','/r:System.Runtime.InteropServices.WindowsRuntime.dll',"/r:$env:WINDIR\System32\WinMetadata\Windows.Foundation.winmd","/r:$env:WINDIR\System32\WinMetadata\Windows.Devices.winmd","/r:$env:WINDIR\System32\WinMetadata\Windows.Networking.winmd","/r:$env:WINDIR\System32\WinMetadata\Windows.Security.winmd"
& $csc @options /target:winexe /main:DeskHarbor.Program "/win32manifest:$manifest" "/win32icon:$icon" "/out:$appExe" $meta @common
if ($LASTEXITCODE) { throw '主程序编译失败。' }
& $csc @options /target:winexe /main:DeskHarbor.Setup "/win32icon:$icon" "/out:$setupExe" "/resource:$appExe,DeskHarbor.Payload" $meta @common (Join-Path $PSScriptRoot 'src\Setup.cs')
if ($LASTEXITCODE) { throw '安装程序编译失败。' }
if ($Test) {
    $testExe = Join-Path $outDir 'Nice Desktop.Tests.exe'
    & $csc @options /target:exe /main:DeskHarbor.Tests "/out:$testExe" @common (Join-Path $PSScriptRoot 'src\Setup.cs') (Join-Path $PSScriptRoot 'tests\Tests.cs')
    if ($LASTEXITCODE) { throw '测试编译失败。' }
    & $testExe
    if ($LASTEXITCODE) { throw '测试失败。' }
}
Get-Item -LiteralPath $appExe,$setupExe | Select-Object FullName,Length
