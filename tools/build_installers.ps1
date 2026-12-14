<#
.SYNOPSIS
    Builds the installers from the program folders that tools\build_release.ps1 exported.

.DESCRIPTION
    Reads <OutDir>\stage_windows\Gnomeworks and <OutDir>\stage_linux\Gnomeworks and writes into OutDir:
      Gnomeworks-<version>-windows-setup.exe   Inno Setup (tools\installer\gnomeworks.iss)
      Gnomeworks-<version>-linux-install.sh    tools\installer\install.sh with the game attached (tar.gz)
    Both install for the current user, and run again they upgrade. The version comes from build_info.txt.

.PARAMETER OutDir   The output folder of build_release.ps1.
.PARAMETER Iscc     ISCC.exe of Inno Setup 7 (default: the per-user installation).
#>
param(
    [Parameter(Mandatory = $true)][string]$OutDir,
    [string[]]$Platforms = @('windows', 'linux'),
    [string]$Iscc = "$env:LOCALAPPDATA\Programs\Inno Setup 7\ISCC.exe"
)
$ErrorActionPreference = 'Stop'
$ProjectDir = Split-Path -Parent $PSScriptRoot
$OutDir = (Resolve-Path -LiteralPath $OutDir).ProviderPath.TrimEnd('\')
$Platforms = @($Platforms | ForEach-Object { "$_".Split(',') } | ForEach-Object { $_.Trim().ToLowerInvariant() } | Where-Object { $_ })
$latin1 = [System.Text.Encoding]::GetEncoding(28591)

function Get-Stage([string]$Platform) {
    $root = Join-Path $OutDir "stage_$Platform\Gnomeworks"
    $info = Join-Path $root 'build_info.txt'
    if (-not (Test-Path -LiteralPath $info)) { throw "No exported build in $root (run tools\build_release.ps1 first)" }
    $line = Select-String -LiteralPath $info -Pattern '^version=(\d+\.\d+\.\d+)$' | Select-Object -First 1
    if (-not $line) { throw "No version in $info" }
    [pscustomobject]@{ Root = $root; Version = $line.Matches[0].Groups[1].Value }
}

if ($Platforms -contains 'windows') {
    if (-not (Test-Path -LiteralPath $Iscc)) { throw "Inno Setup not found: $Iscc (https://jrsoftware.org/isdl.php)" }
    $s = Get-Stage 'windows'
    $log = Join-Path $OutDir 'setup_windows.log'
    & $Iscc '/Qp' "/DAppVer=$($s.Version)" "/DStage=$($s.Root)" "/DIconFile=$ProjectDir\assets\icon.ico" "/O$OutDir" (Join-Path $PSScriptRoot 'installer\gnomeworks.iss') > $log
    if ($LASTEXITCODE -ne 0) { throw "Inno Setup failed ($LASTEXITCODE), log: $log" }
    Join-Path $OutDir "Gnomeworks-$($s.Version)-windows-setup.exe"
}

if ($Platforms -contains 'linux') {
    $s = Get-Stage 'linux'
    $tmp = Join-Path $OutDir 'stage_linux_installer'
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Recurse -Force }
    New-Item -ItemType Directory -Path (Join-Path $tmp 'installer') | Out-Null
    $unix = { param($name) [System.IO.File]::ReadAllText((Join-Path $PSScriptRoot "installer\$name"), [System.Text.Encoding]::UTF8).Replace("`r`n", "`n") }
    [System.IO.File]::WriteAllText((Join-Path $tmp 'installer\uninstall.sh'), (& $unix 'uninstall.sh'), $latin1)
    Copy-Item -LiteralPath (Join-Path $ProjectDir 'assets\icon.png') -Destination (Join-Path $tmp 'installer\icon.png')
    $payload = Join-Path $tmp 'payload.tar.gz'
    & "$env:SystemRoot\System32\tar.exe" -czf $payload -C (Split-Path -Parent $s.Root) Gnomeworks -C $tmp installer
    if ($LASTEXITCODE -ne 0) { throw "tar failed ($LASTEXITCODE)" }
    $sha = (Get-FileHash -LiteralPath $payload -Algorithm SHA256).Hash.ToLowerInvariant()
    $head = (& $unix 'install.sh').TrimEnd("`n").Replace('@VERSION@', $s.Version).Replace('@SHA256@', $sha) + "`n__GNOMEWORKS_PAYLOAD__`n"
    $target = Join-Path $OutDir "Gnomeworks-$($s.Version)-linux-install.sh"
    $out = [System.IO.File]::Create($target)
    try {
        $bytes = $latin1.GetBytes($head)
        $out.Write($bytes, 0, $bytes.Length)
        $in = [System.IO.File]::OpenRead($payload)
        try { $in.CopyTo($out) } finally { $in.Dispose() }
    } finally { $out.Dispose() }
    Remove-Item -LiteralPath $tmp -Recurse -Force
    $target
}
