[CmdletBinding()]
param([string]$SetupPath,[string]$AppSource)
$ErrorActionPreference = 'Stop'
$repositoryPath = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
if (-not $SetupPath) { $SetupPath = Join-Path $repositoryPath 'release\Створ-Setup.exe' }
$SetupPath = (Resolve-Path -LiteralPath $SetupPath).Path
$appVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($SetupPath).ProductVersion.Trim()
if (-not $AppSource) {
    $AppSource=Join-Path $repositoryPath "release\Створ-$appVersion.exe"
    if(-not (Test-Path -LiteralPath $AppSource)){$AppSource=Join-Path $repositoryPath 'release\Створ.exe'}
}
$AppSource=(Resolve-Path -LiteralPath $AppSource).Path
$testId = Get-Date -Format 'yyyyMMdd-HHmmss'
$evidencePath = Join-Path $repositoryPath "analysis\installer-$appVersion\$testId"
$installPath = Join-Path $evidencePath 'Установленная программа'
$groupName = 'Створ'
$groupPath = Join-Path ([Environment]::GetFolderPath('Programs')) $groupName
$desktopLink = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'Створ.lnk'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\{9287C7C0-4E93-4D86-9789-496A67B823FA}_is1'
$associationKey = 'HKCU:\Software\Classes\Stvor.Project.Installed'
$extensionKey = 'HKCU:\Software\Classes\.gidro'
if (Test-Path -LiteralPath $uninstallKey) { throw 'Установленная версия уже зарегистрирована. Проверка не будет её заменять.' }
if (Test-Path -LiteralPath $associationKey) { throw 'Регистрация установленной версии уже существует.' }
if (Test-Path -LiteralPath $groupPath) { throw 'Группа меню Пуск уже существует. Проверка не будет её заменять.' }
New-Item -ItemType Directory -Path $evidencePath -Force | Out-Null
$desktopBytes = if (Test-Path -LiteralPath $desktopLink) { [IO.File]::ReadAllBytes($desktopLink) } else { $null }
$originalDefault = if (Test-Path -LiteralPath $extensionKey) { (Get-Item -LiteralPath $extensionKey).GetValue('') } else { $null }
$portableCommandKey = 'HKCU:\Software\Classes\Stvor.Project\shell\open\command'
$originalPortableCommand = if (Test-Path -LiteralPath $portableCommandKey) { (Get-Item -LiteralPath $portableCommandKey).GetValue('') } else { $null }
$checks = [Collections.Generic.List[string]]::new()
$appProcess = $null
function Check([bool]$Condition, [string]$Description) {
    if (-not $Condition) { throw "FAIL: $Description" }
    $checks.Add($Description)
}
function RunInstaller([string]$LogName) {
    $arguments = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/SP-', "/DIR=`"$installPath`"", "/GROUP=`"$groupName`"", '/TASKS="desktopicon,fileassoc"', "/LOG=`"$(Join-Path $evidencePath $LogName)`"")
    $process = Start-Process -FilePath $SetupPath -ArgumentList $arguments -WindowStyle Hidden -PassThru
    if (-not $process.WaitForExit(60000)) { throw 'Тайм-аут установки.' }
    Check ($process.ExitCode -eq 0) "Installer $LogName exit code 0"
}
function UninstallTest {
    $uninstaller = Join-Path $installPath 'unins000.exe'
    if (Test-Path -LiteralPath $uninstaller) {
        $arguments = @('/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', "/LOG=`"$(Join-Path $evidencePath 'uninstall.log')`"")
        $process = Start-Process -FilePath $uninstaller -ArgumentList $arguments -WindowStyle Hidden -PassThru
        if (-not $process.WaitForExit(60000)) { throw 'Тайм-аут удаления.' }
        Check ($process.ExitCode -eq 0) 'Uninstaller exit code 0'
    }
}
try {
    RunInstaller 'install.log'
    $installedExe = Join-Path $installPath 'Створ.exe'
    $sourceExe = $AppSource
    Check ((Get-FileHash -LiteralPath $installedExe).Hash -eq (Get-FileHash -LiteralPath $sourceExe).Hash) 'Installed executable matches published binary'
    Check ((Get-ItemProperty -LiteralPath $uninstallKey).DisplayVersion -eq $appVersion) "Windows Apps lists version $appVersion"
    $shell = New-Object -ComObject WScript.Shell
    Check ($shell.CreateShortcut($desktopLink).TargetPath -eq $installedExe) 'Desktop shortcut points to installed executable'
    Check ($shell.CreateShortcut((Join-Path $groupPath 'Створ.lnk')).TargetPath -eq $installedExe) 'Start menu shortcut points to installed executable'
    Check (Test-Path -LiteralPath (Join-Path $groupPath 'Удалить Створ.lnk')) 'Start menu uninstall shortcut exists'
    Check ((Get-Item -LiteralPath "$associationKey\shell\open\command").GetValue('') -eq "`"$installedExe`" `"%1`"") 'Project open command quotes executable and project paths'
    Check ((Get-Item -LiteralPath "$extensionKey\OpenWithProgids").GetValueNames() -contains 'Stvor.Project.Installed') 'Installed application registered in Open with'
    $expectedDefault = if ($null -eq $originalDefault) { 'Stvor.Project.Installed' } else { $originalDefault }
    Check ((Get-Item -LiteralPath $extensionKey).GetValue('') -eq $expectedDefault) 'Existing project association respected'
    $samplePath = Join-Path $installPath 'Пользовательский проект.gidro'
    Copy-Item -LiteralPath (Join-Path $repositoryPath 'analysis\profile-sheet-0.12.2\Подвал-и-УВВ.gidro') -Destination $samplePath
    Copy-Item -LiteralPath $samplePath -Destination "$samplePath.bak"
    $sampleHash = (Get-FileHash -LiteralPath $samplePath).Hash
    $expectedTitle = (Get-Content -LiteralPath $samplePath -Raw | ConvertFrom-Json).Charts.'0'.Title
    $appProcess = Start-Process -FilePath $installedExe -ArgumentList "`"$samplePath`"" -WindowStyle Hidden -PassThru
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    do {
        Start-Sleep -Milliseconds 250
        $appProcess.Refresh()
    } until ($appProcess.HasExited -or $appProcess.MainWindowTitle.Contains($expectedTitle) -or [DateTime]::UtcNow -gt $deadline)
    Check (-not $appProcess.HasExited -and $appProcess.MainWindowHandle -ne 0) 'Installed application starts and creates its main window'
    $windowTitle = $appProcess.MainWindowTitle
    Check ($windowTitle.Contains($expectedTitle)) 'Installed application opens project supplied on command line'
    Start-Sleep -Milliseconds 500
    $appProcess.CloseMainWindow() | Out-Null
    Check ($appProcess.WaitForExit(15000)) 'Application closes normally'
    RunInstaller 'reinstall.log'
    Check ((Get-FileHash -LiteralPath $samplePath).Hash -eq $sampleHash) 'Reinstall preserves user project'
    Check ((Get-FileHash -LiteralPath "$samplePath.bak").Hash -eq $sampleHash) 'Reinstall preserves backup'
    UninstallTest
    Check (-not (Test-Path -LiteralPath $installedExe)) 'Uninstall removes application executable'
    Check (-not (Test-Path -LiteralPath $uninstallKey)) 'Uninstall removes Windows Apps entry'
    Check (-not (Test-Path -LiteralPath $associationKey)) 'Uninstall removes installed ProgID'
    Check (-not (Test-Path -LiteralPath 'HKCU:\Software\Stvor\InstalledCapabilities')) 'Uninstall removes installed capabilities'
    $remainingOpenWith = if (Test-Path -LiteralPath "$extensionKey\OpenWithProgids") { (Get-Item -LiteralPath "$extensionKey\OpenWithProgids").GetValueNames() } else { @() }
    Check (-not ($remainingOpenWith -contains 'Stvor.Project.Installed')) 'Uninstall removes own Open with entry'
    Check (-not (Test-Path -LiteralPath $desktopLink)) 'Uninstall removes its desktop shortcut'
    Check (-not (Test-Path -LiteralPath $groupPath)) 'Uninstall removes its Start menu group'
    Check ((Get-FileHash -LiteralPath $samplePath).Hash -eq $sampleHash) 'Uninstall preserves user project'
    Check ((Get-FileHash -LiteralPath "$samplePath.bak").Hash -eq $sampleHash) 'Uninstall preserves backup'
    $currentDefault = if (Test-Path -LiteralPath $extensionKey) { (Get-Item -LiteralPath $extensionKey).GetValue('') } else { $null }
    Check ($currentDefault -eq $originalDefault) 'Original project default survives uninstall'
    $currentPortableCommand = if (Test-Path -LiteralPath $portableCommandKey) { (Get-Item -LiteralPath $portableCommandKey).GetValue('') } else { $null }
    Check ($currentPortableCommand -eq $originalPortableCommand) 'Portable registration survives uninstall'
    $result = [pscustomobject]@{ Status = 'PASS'; Date = (Get-Date -Format o); Setup = $SetupPath; SHA256 = (Get-FileHash -LiteralPath $SetupPath).Hash; WindowTitle = $windowTitle; Checks = $checks.ToArray() }
    $result | ConvertTo-Json -Depth 4 | Set-Content -LiteralPath (Join-Path $evidencePath 'results.json') -Encoding utf8
    $result
}
finally {
    if ($appProcess -and -not $appProcess.HasExited) { $appProcess.CloseMainWindow() | Out-Null; $appProcess.WaitForExit(5000) | Out-Null }
    if (Test-Path -LiteralPath $uninstallKey) { UninstallTest }
    if ($null -ne $desktopBytes) { [IO.File]::WriteAllBytes($desktopLink, $desktopBytes) }
}
