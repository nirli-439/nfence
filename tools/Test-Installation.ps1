param([string]$ReleaseExe = (Join-Path $PSScriptRoot '..\dist\nFence.exe'))
$ErrorActionPreference = 'Stop'
$ReleaseExe = [IO.Path]::GetFullPath($ReleaseExe)
$installed = Join-Path $env:LOCALAPPDATA 'Programs\nFence\nFence.exe'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
function Launch-AndWait([string]$Exe, [string]$Argument) {
    $process = Start-Process -FilePath $Exe -ArgumentList $Argument -WindowStyle Hidden -PassThru
    if (-not $process.WaitForExit(15000)) { throw "$Argument did not complete." }
    if ($process.ExitCode -ne 0) { throw "$Argument failed: $($process.ExitCode)" }
}
Launch-AndWait $ReleaseExe '--install'
Start-Sleep -Seconds 2
$settings = Join-Path $env:APPDATA 'nFence\settings.json'
$layoutBefore = (Get-FileHash -LiteralPath $settings).Hash
$startupBefore = (Get-ItemProperty -LiteralPath $runKey).nFence
try {
    # Updating must respect an explicit opt-out from Windows startup.
    Remove-ItemProperty -LiteralPath $runKey -Name nFence -ErrorAction SilentlyContinue
    Launch-AndWait $ReleaseExe '--install'
    Start-Sleep -Seconds 2
    if ((Get-ItemProperty -LiteralPath $runKey).nFence) { throw 'Update reset the startup preference.' }
    Launch-AndWait $installed '--show'
    Launch-AndWait $installed '--toggle'
    Launch-AndWait $installed '--toggle'
    $instances = @(Get-Process nFence | Where-Object Path -eq $installed)
    if ($instances.Count -ne 1) { throw 'Remote commands created extra instances.' }
    if ((Get-FileHash -LiteralPath $settings).Hash -ne $layoutBefore) { throw 'Update changed the saved layout.' }
    $registration = Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\nFence'
    $expectedVersion = (Get-Item -LiteralPath $ReleaseExe).VersionInfo.FileVersion
    if (([version]$registration.DisplayVersion).ToString(3) -ne ([version]$expectedVersion).ToString(3)) { throw 'Installed Apps version mismatch.' }
    $shortcutPath = Join-Path ([Environment]::GetFolderPath('Programs')) 'nFence.lnk'
    $shortcut = (New-Object -ComObject WScript.Shell).CreateShortcut($shortcutPath)
    if ($shortcut.TargetPath -ne $installed -or $shortcut.Arguments -ne '--show') { throw 'Start menu shortcut mismatch.' }
    $parseTokens = $null
    $parseErrors = $null
    [void][System.Management.Automation.Language.Parser]::ParseFile((Join-Path (Split-Path $installed) 'Uninstall.ps1'), [ref]$parseTokens, [ref]$parseErrors)
    if ($parseErrors.Count) { throw 'Generated uninstaller has syntax errors.' }
    Write-Host 'PASS: installation, update, startup preference, Start menu, version, remote commands, single instance, saved layout, uninstall syntax.'
} finally {
    if ($startupBefore) { Set-ItemProperty -LiteralPath $runKey -Name nFence -Value $startupBefore }
    else { Remove-ItemProperty -LiteralPath $runKey -Name nFence -ErrorAction SilentlyContinue }
}
