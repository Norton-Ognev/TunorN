param(
    [string]$GoCommand = "go",
    [string]$OutputPath = ""
)

$ErrorActionPreference = "Stop"
$repo = Split-Path -Parent $PSScriptRoot
$source = Join-Path $repo "third_party\warpscout"
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $outputDirectory = $env:TUNOR_OUT
    if ([string]::IsNullOrWhiteSpace($outputDirectory)) {
        $outputDirectory = Join-Path $repo "build-out"
    }
    $OutputPath = Join-Path $outputDirectory "warpscout.exe"
}
$OutputPath = [IO.Path]::GetFullPath($OutputPath)

if (-not (Test-Path (Join-Path $source "go.mod"))) {
    throw "WARPSCOUT source not found: $source"
}
$goVersion = & $GoCommand version 2>&1
if ($LASTEXITCODE -ne 0) { throw "Go is required to build WARPSCOUT: $goVersion" }
if ($goVersion -notmatch 'go version go(?<major>\d+)\.(?<minor>\d+)\.(?<patch>\d+)') {
    throw "Could not read the Go version: $goVersion"
}
$major = [int]$Matches.major
$minor = [int]$Matches.minor
$patch = [int]$Matches.patch
if ($major -lt 1 -or ($major -eq 1 -and ($minor -lt 26 -or ($minor -eq 26 -and $patch -lt 3)))) {
    throw "WARPSCOUT requires Go 1.26.3 or newer. Found: $goVersion"
}

New-Item -ItemType Directory -Force -Path (Split-Path -Parent $OutputPath) | Out-Null
$licenseOutput = Join-Path (Split-Path -Parent $OutputPath) "warpscout-licenses"
$env:CGO_ENABLED = "0"
$env:GOOS = "windows"
$env:GOARCH = "amd64"
Push-Location $source
try {
    & $GoCommand build -trimpath -ldflags "-s -w" -o $OutputPath .
    if ($LASTEXITCODE -ne 0) { throw "WARPSCOUT build failed (exit $LASTEXITCODE)." }
    $previousErrorActionPreference = $ErrorActionPreference
    try {
        # Windows PowerShell turns native stderr lines into terminating errors when
        # ErrorActionPreference is Stop. go-licenses uses stderr for non-fatal warnings.
        $ErrorActionPreference = "Continue"
        $licenseLog = & $GoCommand run github.com/google/go-licenses@v1.6.0 save . "--save_path=$licenseOutput" --force 2>&1
        $licenseExitCode = $LASTEXITCODE
    }
    finally { $ErrorActionPreference = $previousErrorActionPreference }
    if ($licenseExitCode -ne 0) {
        $detail = ($licenseLog | ForEach-Object { $_.ToString() }) -join [Environment]::NewLine
        throw "Could not collect WARPSCOUT dependency licenses (exit $licenseExitCode).`n$detail"
    }
    foreach ($line in $licenseLog) { Write-Host $line }
}
finally { Pop-Location }
Write-Host "Built WARPSCOUT: $OutputPath"
Write-Host "Saved dependency licenses: $licenseOutput"
