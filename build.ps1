$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$stage = Join-Path $PSScriptRoot 'bin\stage'
New-Item -ItemType Directory -Force $stage | Out-Null
$finder = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vs = & $finder -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (!$vs) { throw 'Install Visual Studio Build Tools with Desktop development with C++.' }
$dev = Join-Path $vs 'Common7\Tools\VsDevCmd.bat'
cmd /d /c "call `"$dev`" -arch=x64 -host_arch=x64 >nul && cl /nologo /EHsc /O2 /MT /LD DesktopLayout.cpp /Fobin\stage\Layout.obj /Febin\stage\OrbitLayout.dll /link gdi32.lib shell32.lib ole32.lib user32.lib uuid.lib"
if ($LASTEXITCODE) { throw 'Shell integration build failed.' }
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /target:winexe /optimize+ /codepage:65001 /resource:assets\Orbit-mark.png,Orbit.Mark /resource:assets\Orbit-wordmark.png,Orbit.Wordmark /win32icon:Orbit.ico /win32manifest:app.manifest /out:bin\stage\Orbit.exe /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.Xml.Linq.dll Orbit.cs Appearance.cs Drawer.cs Satellite.cs SatelliteComposer.cs SatelliteVisual.cs Recycler.cs RecyclerVisual.cs Resize.cs ResizeMotion.cs Notebook.cs NotebookEntry.cs NotebookMotion.cs NotebookVisual.cs NoteRemoval.cs NoteReturnFlight.cs SatelliteSchedule.cs SatelliteCursor.cs
if ($LASTEXITCODE) { throw 'Orbit build failed.' }
$target = Join-Path $PSScriptRoot 'bin\Orbit.exe'
$running = @(Get-Process -Name Orbit -ErrorAction SilentlyContinue | Where-Object Path -eq $target)
if ($running.Count) {
    $close = Start-Process -FilePath (Join-Path $stage 'Orbit.exe') -ArgumentList '--close' -WindowStyle Hidden -Wait -PassThru
    if ($close.ExitCode -ne 0) { throw 'Could not request a normal exit from Orbit.' }
    foreach ($p in $running) { if (!$p.WaitForExit(8000)) { throw 'Orbit did not finish exiting.' } }
}
Copy-Item -LiteralPath "$stage\OrbitLayout.dll","$stage\Orbit.exe" -Destination (Split-Path $target) -Force
$desktop = [Environment]::GetFolderPath('DesktopDirectory')
$link = (New-Object -ComObject WScript.Shell).CreateShortcut((Join-Path $desktop 'Orbit.lnk'))
$link.TargetPath = $target
$link.WorkingDirectory = Split-Path $target
$link.IconLocation = "$target,0"
$link.Description = 'Orbit 桌面暂存区'
$link.Save()
$desktopVerb = [Microsoft.Win32.Registry]::CurrentUser.CreateSubKey('Software\Classes\DesktopBackground\Shell\Orbit.Arrange')
try {
    $desktopVerb.SetValue('', '使用 Orbit 整理桌面图标')
    $desktopVerb.SetValue('Icon', "$target,0")
    $verbCommand = $desktopVerb.CreateSubKey('command')
    try { $verbCommand.SetValue('', '"' + $target + '" --arrange-desktop') }
    finally { $verbCommand.Dispose() }
}
finally { $desktopVerb.Dispose() }
if ($running.Count) { Start-Process -FilePath $target }
