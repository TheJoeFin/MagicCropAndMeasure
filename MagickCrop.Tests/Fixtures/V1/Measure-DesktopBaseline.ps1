#requires -Version 7.0
[CmdletBinding(DefaultParameterSetName = 'Measure')]
param(
    [Parameter(Mandatory)]
    [string] $OutputDirectory,

    [Parameter(Mandatory, ParameterSetName = 'Measure')]
    [string] $Executable,

    [Parameter(Mandatory, ParameterSetName = 'Prepare')]
    [switch] $PrepareOnly,

    [Parameter(ParameterSetName = 'Measure')]
    [ValidateRange(1, 10)]
    [int] $StartupRuns = 5,

    [Parameter(ParameterSetName = 'Measure')]
    [switch] $CyclesOnly,

    [Parameter(ParameterSetName = 'Measure')]
    [ValidateRange(1, 10)]
    [int] $Cycles = 5
)

$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'The v1 desktop baseline requires Windows.' }
if (-not $PrepareOnly) {
    if (-not (Test-Path -LiteralPath $Executable -PathType Leaf)) { throw 'Specify a MagickCrop executable file.' }
    $Executable = (Resolve-Path -LiteralPath $Executable).ProviderPath
}
$OutputDirectory = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if (Test-Path -LiteralPath $OutputDirectory) { throw 'Choose a new results directory.' }
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName
$imagePath = Join-Path $output 'large-baseline-24mp.jpg'

function New-LargeImage([string] $path) {
    Add-Type -AssemblyName System.Drawing
    $bitmap = [Drawing.Bitmap]::new(6000, 4000, [Drawing.Imaging.PixelFormat]::Format24bppRgb)
    try {
        $graphics = [Drawing.Graphics]::FromImage($bitmap)
        $brush = [Drawing.SolidBrush]::new([Drawing.Color]::Black)
        try {
            $random = [Random]::new(9515)
            for ($y = 0; $y -lt $bitmap.Height; $y += 32) {
                for ($x = 0; $x -lt $bitmap.Width; $x += 32) {
                    $brush.Color = [Drawing.Color]::FromArgb($random.Next(256), $random.Next(256), $random.Next(256))
                    $graphics.FillRectangle($brush, $x, $y, 32, 32)
                }
            }
        }
        finally {
            $brush.Dispose()
            $graphics.Dispose()
        }
        $bitmap.Save($path, [Drawing.Imaging.ImageFormat]::Jpeg)
    }
    finally {
        $bitmap.Dispose()
    }
}

function Wait-ForWindow([Diagnostics.Process] $app, [Diagnostics.Stopwatch] $timer) {
    if (-not $app.WaitForInputIdle(30000)) { throw 'The app did not reach input idle in 30 seconds.' }
    do {
        $app.Refresh()
        if ($app.HasExited) { throw "The app exited before startup completed (exit $($app.ExitCode))." }
        if ($app.MainWindowHandle -ne [IntPtr]::Zero -and $app.Responding) {
            return [long] $timer.ElapsedMilliseconds
        }
        Start-Sleep -Milliseconds 50
    } while ($timer.ElapsedMilliseconds -lt 30000)

    throw 'The app did not expose a responding main window in 30 seconds.'
}

function Assert-CaptureWindow([Diagnostics.Process] $app, [IntPtr] $window) {
    $app.Refresh()
    if ($app.HasExited) {
        throw "The app exited (code $($app.ExitCode)). Use the sidebar file X, not the window X, during the cycles."
    }
    if ($window -eq [IntPtr]::Zero -or $app.MainWindowHandle -ne $window -or -not $app.Responding) {
        throw 'The original app window is missing or not responding. Check for an error or dialog in the app.'
    }
}

function Read-StageConfirmation([Diagnostics.Process] $app, [IntPtr] $window, [string] $token, [string] $instruction) {
    Write-Host $instruction
    do {
        Assert-CaptureWindow $app $window
        $answer = (Read-Host "After checking the app, type $token (or ABORT to stop)").Trim()
        if ($answer -eq 'ABORT') { throw 'Operator stopped the capture.' }
    } until ($answer -eq $token)
    Start-Sleep -Seconds 2
    Assert-CaptureWindow $app $window
}

function Assert-VisibleControl([IntPtr] $window, [string] $automationId, [string] $expected) {
    $root = [Windows.Automation.AutomationElement]::FromHandle($window)
    $condition = [Windows.Automation.PropertyCondition]::new(
        [Windows.Automation.AutomationElement]::AutomationIdProperty, $automationId)
    $control = $root.FindFirst([Windows.Automation.TreeScope]::Descendants, $condition)
    if ($null -eq $control -or $control.Current.IsOffscreen -or -not $control.Current.IsEnabled) {
        throw "Could not verify $expected in the original app window (UI Automation ID: $automationId). Keep that window restored, not minimized."
    }
}

function Get-ImageLandmarks([string] $path, [switch] $Rotated) {
    $width, $height = if ($Rotated) { 4000, 6000 } else { 6000, 4000 }
    $bitmap = [Drawing.Bitmap]::new($path)
    try {
        if ($bitmap.Width -ne $width -or $bitmap.Height -ne $height) {
            throw "'$path' is $($bitmap.Width) x $($bitmap.Height); expected $width x $height."
        }
        # Sample inside asymmetric color tiles, away from transitions between colors.
        foreach ($point in ((528, 400), (1040, 1872), (4048, 2512))) {
            $x, $y = if ($Rotated) { (3999 - $point[1]), $point[0] } else { $point }
            $bitmap.GetPixel($x, $y)
        }
    }
    finally {
        $bitmap.Dispose()
    }
}

function Get-VerifiedWorkingImage([IO.FileInfo[]] $files, [string[]] $previousPaths,
                                  [Drawing.Color[]] $landmarks, [string] $stage, [string] $scratch) {
    $working = @($files | Where-Object {
        $_.DirectoryName -eq $scratch -and $_.FullName -notin $previousPaths -and
            $_.Length -gt 0 -and $_.Extension -in '.jpg', '.jpeg', '.png'
    })
    if ($working.Count -ne 1) {
        throw "Expected one new nonempty working image after '$stage'; found $($working.Count) directly in '$scratch'. Use only the requested action in the captured app window."
    }
    $actual = @(Get-ImageLandmarks $working[0].FullName -Rotated:($stage -eq 'edit'))
    for ($i = 0; $i -lt $landmarks.Count; $i++) {
        foreach ($channel in 'R', 'G', 'B') {
            if ([Math]::Abs([int] $actual[$i].$channel - [int] $landmarks[$i].$channel) -gt 24) {
                throw "'$($working[0].FullName)' did not match the fixture's expected '$stage' landmarks. Open the generated fixture and use Rotate 90° CW, not CCW."
            }
        }
    }
    return $working[0]
}

function New-Sample([Diagnostics.Process] $app, [IO.FileInfo[]] $files, [int] $run, [int] $cycle,
                    [string] $stage, [Nullable[long]] $startupMs) {
    [pscustomobject] @{
        Run = $run
        Cycle = $cycle
        Stage = $stage
        StartupMs = $startupMs
        PrivateBytes = $app.PrivateMemorySize64
        WorkingSetBytes = $app.WorkingSet64
        Handles = $app.HandleCount
        TempFiles = $files.Count
        TempBytes = [long] ($files | Measure-Object -Property Length -Sum).Sum
        ActionMs = $null
        WorkingImage = $null
    }
}

function Read-ActionMilliseconds([int] $cycle, [string] $stage) {
    while ($true) {
        $answer = (Read-Host "Cycle $cycle $stage duration in whole milliseconds (or ABORT)").Trim()
        if ($answer -eq 'ABORT') { throw 'Operator stopped before providing all measured timings.' }
        $ms = 0L
        if ($answer -match '^[0-9]+$' -and [long]::TryParse($answer, [ref] $ms) -and $ms -gt 0) {
            return $ms
        }
        Write-Host 'Enter a positive measured duration in milliseconds, not seconds, an estimate, or a blank.'
    }
}

function Get-TimingReference([double[]] $values) {
    if ($values.Count -eq 0) { return $null }
    $sorted = @($values | Sort-Object)
    $middle = $sorted.Count -shr 1
    $median = if ($sorted.Count % 2) { $sorted[$middle] } else { ($sorted[$middle - 1] + $sorted[$middle]) / 2 }
    [ordered] @{
        MedianMs = $median
        ReferenceCeilingMs = $median + [Math]::Max(100.0, 0.2 * $median)
    }
}

function Get-CycleSummary($samples, [int] $cycleCount) {
    $open = @($samples | Where-Object Stage -eq 'open')
    $edit = @($samples | Where-Object Stage -eq 'edit')
    $closed = @($samples | Where-Object Stage -eq 'close' | Sort-Object { [int] $_.Cycle })
    if ($open.Count -ne $cycleCount -or $edit.Count -ne $cycleCount -or $closed.Count -ne $cycleCount) {
        throw "Expected $cycleCount samples of each cycle stage; no reference summary will be produced."
    }
    foreach ($cycle in 1..$cycleCount) {
        $cycleOpen = @($open | Where-Object Cycle -eq $cycle)
        $cycleEdit = @($edit | Where-Object Cycle -eq $cycle)
        $cycleClose = @($closed | Where-Object Cycle -eq $cycle)
        if ($cycleOpen.Count -ne 1 -or $cycleEdit.Count -ne 1 -or $cycleClose.Count -ne 1 -or
            [long] $cycleOpen[0].ActionMs -le 0 -or [long] $cycleEdit[0].ActionMs -le 0 -or
            -not $cycleOpen[0].WorkingImage -or -not $cycleEdit[0].WorkingImage) {
            throw "Cycle $cycle is missing verified stages or measured timings; no reference summary will be produced."
        }
    }
    $startup = @($samples | Where-Object Stage -eq 'startup')
    $firstToLastClose = [ordered] @{}
    foreach ($metric in 'PrivateBytes', 'WorkingSetBytes', 'Handles', 'TempFiles', 'TempBytes') {
        $firstToLastClose[$metric] = [long] $closed[-1].$metric - [long] $closed[0].$metric
    }
    [ordered] @{
        CompletedCycles = $cycleCount
        FirstStartupMs = if ($startup.Count) { $startup[0].StartupMs }
        WarmStartup = Get-TimingReference @($startup | Select-Object -Skip 1 -ExpandProperty StartupMs)
        Open = Get-TimingReference $open.ActionMs
        Edit = Get-TimingReference $edit.ActionMs
        FirstToLastCloseDelta = $firstToLastClose
    }
}

function Complete-StartupRun([Diagnostics.Process] $app) {
    $app.Refresh()
    if (-not $app.HasExited -and (-not $app.CloseMainWindow() -or -not $app.WaitForExit(10000))) {
        Write-Host 'Close this Magick Crop window so the next run can start.'
        $app.WaitForExit()
    }
    if ($app.ExitCode -ne 0) { throw "The startup process exited with code $($app.ExitCode)." }
}

New-LargeImage $imagePath
$manifest = [ordered] @{
    CapturedUtc = [DateTimeOffset]::UtcNow.ToString('O')
    OSVersion = [Environment]::OSVersion.Version.ToString()
    OSArchitecture = [Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString()
    LogicalProcessors = [Environment]::ProcessorCount
    PowerShellVersion = $PSVersionTable.PSVersion.ToString()
    Image = [IO.Path]::GetFileName($imagePath)
    ImageWidth = 6000
    ImageHeight = 4000
    ImageSha256 = (Get-FileHash -LiteralPath $imagePath).Hash
}
Write-Host "24 MP fixture: $imagePath"
$manifestPath = Join-Path $output 'environment.json'
if ($PrepareOnly) {
    $manifest | ConvertTo-Json | Set-Content -LiteralPath $manifestPath
    return
}

$manifest.ExecutableSha256 = (Get-FileHash -LiteralPath $Executable).Hash
$manifest.ExecutableVersion = [Diagnostics.FileVersionInfo]::GetVersionInfo($Executable).FileVersion
do {
    $displayScale = (Read-Host 'Enter the actual Windows display scale for this run (e.g. 150%, or ABORT)').Trim()
    if ($displayScale -eq 'ABORT') { throw 'Operator stopped the capture before launch.' }
} until ($displayScale -match '^[1-9][0-9]{0,2}%?$')
$manifest.DisplayScale = $displayScale.TrimEnd('%')
do {
    $timingMethod = (Read-Host 'Choose the action timing source: VIDEO (recommended), STOPWATCH, or ABORT').Trim().ToLowerInvariant()
    if ($timingMethod -eq 'abort') { throw 'Operator stopped the capture before launch.' }
} until ($timingMethod -in 'video', 'stopwatch')
$manifest.ActionTimingMethod = $timingMethod
$manifest.StartupRuns = if ($CyclesOnly) { 0 } else { $StartupRuns }
$manifest.Cycles = $Cycles
$manifest.CycleCaptureStatus = 'Incomplete'
$manifest | ConvertTo-Json | Set-Content -LiteralPath $manifestPath
$csv = Join-Path $output 'samples.csv'
$samples = [Collections.Generic.List[object]]::new()

function Add-Sample($sample) {
    $sample | Export-Csv -LiteralPath $csv -NoTypeInformation -Append
    $samples.Add($sample)
}

$launches = if ($CyclesOnly) { 1 } else { $StartupRuns }
Write-Host 'Close other Magick Crop instances. The script closes startup-only windows; keep the final window open through the last sidebar close.'
for ($run = 1; $run -le $launches; $run++) {
    $scratch = [IO.Directory]::CreateDirectory((Join-Path $output "app-temp-$run")).FullName
    $start = [Diagnostics.ProcessStartInfo]::new($Executable)
    $start.WorkingDirectory = [IO.Path]::GetDirectoryName($Executable)
    $start.UseShellExecute = $false
    $start.Environment['TMP'] = $scratch
    $start.Environment['TEMP'] = $scratch
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $app = [Diagnostics.Process]::Start($start)
    try {
        $startupMs = Wait-ForWindow $app $timer
        $window = $app.MainWindowHandle
        Assert-CaptureWindow $app $window
        if (-not $CyclesOnly) {
            Write-Host "Run $run/$launches reached a responding main window in $startupMs ms."
            $files = @(Get-ChildItem -LiteralPath $scratch -File -Recurse -Force)
            Add-Sample (New-Sample $app $files $run 0 'startup' $startupMs)
        }
        if ($run -lt $launches) {
            Complete-StartupRun $app
            continue
        }

        Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
        $landmarks = @(Get-ImageLandmarks $imagePath)
        Read-StageConfirmation $app $window 'READY' 'Confirm the welcome screen is visible. Start the recording or have the stopwatch ready.'
        Assert-VisibleControl $window 'OpenFileButton' 'the welcome screen Open Image button'
        $files = @(Get-ChildItem -LiteralPath $scratch -File -Recurse -Force)
        Add-Sample (New-Sample $app $files $run 0 'before-cycles' $null)
        $stageInstructions = @{
            open = "Use Open Image... and select '$imagePath'. Time from accepting the file dialog until the landscape image is rendered, busy indicator clears, and controls are enabled. Leave the Transform tab with Rotate 90° CW visible."
            edit = 'Click Transform > Rotate 90° CW once. Time from that click until the portrait image is rendered, busy indicator clears, and controls are enabled.'
            close = 'Use the sidebar file X (not the window X). Confirm the image is gone and the welcome screen has returned.'
        }
        for ($cycle = 1; $cycle -le $Cycles; $cycle++) {
            Write-Host "Cycle $cycle/$Cycles (return to this terminal after each action)."
            foreach ($stage in 'open', 'edit', 'close') {
                Read-StageConfirmation $app $window ($stage.ToUpperInvariant()) $stageInstructions[$stage]
                $previousPaths = $files.FullName
                $files = @(Get-ChildItem -LiteralPath $scratch -File -Recurse -Force)
                $sample = New-Sample $app $files $run $cycle $stage $null
                if ($stage -eq 'close') {
                    Assert-VisibleControl $window 'OpenFileButton' 'the welcome screen Open Image button after sidebar close'
                }
                else {
                    Assert-VisibleControl $window 'Rotate90CwMenuItem' 'the visible, enabled Transform > Rotate 90° CW command'
                    $working = Get-VerifiedWorkingImage $files $previousPaths $landmarks $stage $scratch
                    $sample.WorkingImage = [IO.Path]::GetRelativePath($output, $working.FullName)
                    if ($timingMethod -eq 'stopwatch') {
                        $sample.ActionMs = Read-ActionMilliseconds $cycle $stage
                    }
                }
                Assert-CaptureWindow $app $window
                Add-Sample $sample
                Write-Host "Verified cycle $cycle $stage."
            }
        }

        Write-Host 'Resource stages captured. The script will close the app. Stop the recording if used.'
        Complete-StartupRun $app
    }
    catch {
        Write-Host "Capture incomplete. Keep the evidence in '$output'; close the captured app window if still open and use a new results directory for a fresh run."
        throw
    }
    finally {
        $app.Dispose()
    }
}

if ($timingMethod -eq 'video') {
    Write-Host 'Transcribe the recorded action durations now. Use elapsed video milliseconds, never the time between terminal prompts. Abort if any timing is missing or unreliable.'
    foreach ($sample in $samples | Where-Object Stage -in 'open', 'edit') {
        $sample.ActionMs = Read-ActionMilliseconds $sample.Cycle $sample.Stage
        $samples | Export-Csv -LiteralPath $csv -NoTypeInformation
    }
}

$manifest.PerformanceReference = Get-CycleSummary $samples $Cycles
$manifest.CycleCaptureStatus = 'Complete'
$manifest.CompletedUtc = [DateTimeOffset]::UtcNow.ToString('O')
$manifest | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $manifestPath
Write-Host 'Completed capture (provisional references only):'
Write-Host ($manifest.PerformanceReference | ConvertTo-Json -Depth 4)
Write-Host "Samples: $csv"
Write-Host "Environment and reference summary: $manifestPath"
