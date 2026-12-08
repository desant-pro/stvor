[CmdletBinding()]
param(
    [string]$CompilerPath,
    [string]$AppSource,
    [switch]$Publish
)
$ErrorActionPreference = 'Stop'
$repositoryPath = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$projectPath = Join-Path $repositoryPath 'src\GidrNext\GidrNext.csproj'
$projectVersion = ([xml][IO.File]::ReadAllText($projectPath)).Project.PropertyGroup.Version
if (-not $AppSource) { $AppSource = Join-Path $repositoryPath 'release\Створ.exe' }
if ($Publish) {
    $publishPath = Join-Path $repositoryPath "analysis\installer-$projectVersion\publish"
    & dotnet publish $projectPath -c Release -r win-x64 --self-contained true '-p:PublishSingleFile=true' '-p:IncludeNativeLibrariesForSelfExtract=true' -o $publishPath
    if ($LASTEXITCODE -ne 0) { throw 'Не удалось собрать автономную программу.' }
    $AppSource = Join-Path $publishPath 'Stvor.exe'
}
$AppSource = (Resolve-Path -LiteralPath $AppSource).Path
$binaryVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($AppSource).ProductVersion
if ($binaryVersion -ne $projectVersion) { throw "Версия EXE $binaryVersion не совпадает с исходниками $projectVersion. Используйте -Publish." }
if (-not $CompilerPath) {
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA 'Programs\Inno Setup 6\ISCC.exe'),
        (Join-Path ${env:ProgramFiles(x86)} 'Inno Setup 6\ISCC.exe'),
        (Join-Path $env:ProgramFiles 'Inno Setup 6\ISCC.exe')
    )
    $CompilerPath = $candidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not $CompilerPath) { $CompilerPath = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source }
}
if (-not $CompilerPath -or -not (Test-Path -LiteralPath $CompilerPath)) { throw 'Не найден Inno Setup 6. Укажите -CompilerPath с полным путём к ISCC.exe.' }
& $CompilerPath "/DAppSource=$AppSource" (Join-Path $PSScriptRoot 'Stvor.iss')
if ($LASTEXITCODE -ne 0) { throw 'Не удалось собрать установщик.' }
$setupPath = Join-Path $repositoryPath "release\Створ-$binaryVersion-Setup.exe"
$stableSetupPath = Join-Path $repositoryPath 'release\Створ-Setup.exe'
Copy-Item -LiteralPath $setupPath -Destination $stableSetupPath -Force
$hashValue = (Get-FileHash -LiteralPath $setupPath -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText([IO.Path]::ChangeExtension($setupPath, '.sha256'), "$hashValue  $([IO.Path]::GetFileName($setupPath))`n", [Text.UTF8Encoding]::new($false))
[pscustomobject]@{ Setup = $setupPath; SizeMiB = [math]::Round((Get-Item -LiteralPath $setupPath).Length / 1MB, 1); SHA256 = $hashValue }
