#requires -Version 7.0
[CmdletBinding()]
param(
    [string[]] $Suite = @('Appearance', 'Documents', 'Editing', 'Recovery', 'Transforms', 'Geometry', 'Markup', 'Legacy'),
    [string] $ArtifactRoot = (Join-Path $PSScriptRoot 'artifacts'),
    [ValidateRange(5, 120)][int] $TimeoutSeconds = 15,
    [ValidateSet('Light', 'Dark', 'HighContrast')][string] $ExpectedTheme,
    [switch] $List
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
. "$PSScriptRoot\Workspace.Tests.ps1"
. "$PSScriptRoot\EditorWorkflows.Tests.ps1"
$selected = @($Suite -split ',' | ForEach-Object { $_.Trim() } | Select-Object -Unique)
foreach ($name in $selected) {
    if ($name -notin $cases.Suite) { throw "Unknown UI suite '$name'." }
}
$selectedCases = @($cases | Where-Object { $_.Suite -in $selected })
if ($List) {
    $selectedCases | ForEach-Object { [pscustomobject]@{ Suite = $_.Suite; Name = $_.Name } }
    return
}

if (!$IsWindows -or ![Environment]::UserInteractive -or (Get-Process -Id $PID).SessionId -eq 0) {
    throw 'UI tests require an unlocked, interactive Windows desktop.'
}

$repo = Split-Path -Parent $PSScriptRoot
. "$PSScriptRoot\DesktopHarness.ps1"
if (![MagickCropDesktop]::IsInputDesktopAvailable()) {
    throw 'The Windows input desktop is locked or unavailable.'
}

$run = New-Item -ItemType Directory -Path (Join-Path $ArtifactRoot ('run-' + [guid]::NewGuid().ToString('N'))) -Force
$winapp = (Get-Command winapp -CommandType Application).Source
$version = Invoke-BoundedNative $winapp @('--version')
$schema = Invoke-BoundedNative $winapp @('ui', '--cli-schema') | ConvertFrom-Json
if ($schema.schemaVersion -ne '1.0') { throw "Expected WinApp UI schema 1.0; found $($schema.schemaVersion)." }

$theme = Get-DesktopTheme
if ($ExpectedTheme -and $theme -ne $ExpectedTheme) { throw "Expected a $ExpectedTheme desktop, found $theme. No theme settings were changed." }
$architecture = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
if ($architecture -notin @('Arm64', 'X64')) { throw "Unsupported architecture: $architecture." }
$platform = $architecture.ToUpperInvariant()
$project = "$repo\MagickCrop\MagickCrop.csproj"
$dotnet = (Get-Command dotnet -CommandType Application).Source
& $dotnet build $project -c Release "-p:Platform=$platform" --nologo -v:q *> "$($run.FullName)\build.log"
if ($LASTEXITCODE -ne 0) {
    Get-Content -LiteralPath "$($run.FullName)\build.log" -Tail 30 | Out-Host
    throw "Building MagickCrop failed ($LASTEXITCODE). See $($run.FullName)\build.log."
}
$app = Invoke-BoundedNative $dotnet @('msbuild', $project, '-nologo', "-p:Platform=$platform",
    '-p:Configuration=Release', '-getProperty:TargetDir')
$exe = (Get-Item -LiteralPath (Join-Path $app 'MagickCrop.exe')).FullName
$environment = [ordered]@{
    os = [Environment]::OSVersion.Version.ToString()
    architecture = $architecture
    commit = (& git -C $repo rev-parse --short HEAD)
    winapp = $version
    theme = $theme
    executable = $exe
    appAssemblySha256 = (Get-FileHash -LiteralPath (Join-Path $app 'MagickCrop.dll')).Hash
    suites = $selected
}
$environment | ConvertTo-Json | Set-Content -LiteralPath "$($run.FullName)\environment.json"
Write-Host "Desktop UI test artifacts: $($run.FullName)"

function Invoke-WorkspaceCase($Case) {
    $folder = (New-Item -ItemType Directory -Path (Join-Path $run.FullName $Case.Name)).FullName
    $context = [pscustomobject]@{
        Folder = $folder
        Profile = (New-Item -ItemType Directory -Path "$folder\profile").FullName
        Scratch = (New-Item -ItemType Directory -Path "$folder\temp").FullName
        Fixture = (New-Item -ItemType Directory -Path "$folder\fixtures").FullName
        Processes = [System.Collections.Generic.List[System.Diagnostics.Process]]::new()
        Window = $null
        Dpi = $null
    }
    Copy-Item -LiteralPath @("$repo\MagickCrop.Tests\Fixtures\V1\calibration-v1.mcm",
        "$repo\MagickCrop.Tests\Fixtures\V1\legacy-defaults.mcm",
        "$repo\MagickCrop.Tests\Fixtures\V1\calibration-source.png") -Destination $context.Fixture
    $clock = [Diagnostics.Stopwatch]::StartNew()
    $errorText = $null
    try {
        & $Case.Run $context
        if (Get-ChildItem -LiteralPath $context.Profile -Filter 'unhandled-*.log' -Recurse -File) {
            throw 'An unhandled exception was recorded in the isolated app profile.'
        }
    }
    catch {
        $errorText = "$($_.Exception.Message)`n$($_.ScriptStackTrace)"
        Write-Warning "$($Case.Name): $($_.Exception.Message)"
        if ($context.Window) { Save-FailureArtifacts $context 'failure' }
    }
    finally {
        $processIds = @($context.Processes | ForEach-Object Id)
        foreach ($process in $context.Processes) {
            try {
                if (!$process.HasExited) {
                    $process.Kill()
                    if (!$process.WaitForExit(5000)) { throw 'Process did not exit after termination.' }
                }
            }
            catch {
                if (!$process.HasExited) {
                    $errorText += "`nCould not clean up owned PID $($process.Id): $_"
                }
            }
            finally { $process.Dispose() }
        }
    }
    $outcome = if ($errorText) { 'fail' } else { 'pass' }
    Write-Host "$($outcome.ToUpperInvariant()) $($Case.Suite)/$($Case.Name)"
    [pscustomobject]@{
        suite = $Case.Suite
        name = $Case.Name
        outcome = $outcome
        seconds = [math]::Round($clock.Elapsed.TotalSeconds, 3)
        dpi = $context.Dpi
        processIds = $processIds
        details = $errorText
        artifacts = $folder
    }
}

$inputLock = [Threading.Mutex]::new($false, 'Local\MagickCrop.DesktopUiTests')
$isLocked = $false
try {
    try { $isLocked = $inputLock.WaitOne(0) }
    catch [Threading.AbandonedMutexException] { $isLocked = $true }
    if (!$isLocked) { throw 'Another MagickCrop UI test runner is using this desktop.' }
    $results = @($selectedCases | ForEach-Object { Invoke-WorkspaceCase $_ })
}
finally {
    if ($isLocked) { $inputLock.ReleaseMutex() }
    $inputLock.Dispose()
}

$results | ConvertTo-Json -AsArray -Depth 10 | Set-Content -LiteralPath "$($run.FullName)\results.json"
Write-JUnit -Path "$($run.FullName)\junit.xml" -Results $results
Write-Host "Results: $($run.FullName)\results.json"
if (($results | Where-Object outcome -EQ 'fail') -or !$results.Count) { exit 1 }
