Add-Type -AssemblyName System.Drawing.Common, System.Windows.Forms

if (!('MagickCropDesktop' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
public static class MagickCropDesktop
{
    [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr hwnd);
    [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hwnd);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
    [DllImport("user32.dll", SetLastError = true)] private static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool GetUserObjectInformation(IntPtr handle, int index, StringBuilder value, uint length, out uint needed);
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    public static uint Owner(IntPtr hwnd)
    {
        GetWindowThreadProcessId(hwnd, out uint pid);
        return pid;
    }
    public static bool IsInputDesktopAvailable()
    {
        IntPtr desktop = OpenInputDesktop(0, false, 1);
        if (desktop == IntPtr.Zero) return false;
        try
        {
            var name = new StringBuilder(128);
            return GetUserObjectInformation(desktop, 2, name, 256, out _) && name.ToString() == "Default";
        }
        finally { CloseDesktop(desktop); }
    }
    public static void Resize(IntPtr hwnd, int width, int height)
    {
        IntPtr previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
        if (previous == IntPtr.Zero) throw new Win32Exception();
        try
        {
            if (!SetWindowPos(hwnd, IntPtr.Zero, 0, 0, width, height, 0x16))
                throw new Win32Exception();
        }
        finally { SetThreadDpiAwarenessContext(previous); }
    }
}
'@
}

function Invoke-BoundedNative([string] $program, [string[]] $arguments, [int] $seconds = 45) {
    $start = [Diagnostics.ProcessStartInfo]::new($program)
    $start.UseShellExecute = $false
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    foreach ($argument in $arguments) { $start.ArgumentList.Add($argument) }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $stdout = $process.StandardOutput.ReadToEndAsync()
        $stderr = $process.StandardError.ReadToEndAsync()
        if (!$process.WaitForExit($seconds * 1000)) {
            $process.Kill()
            throw "$program $($arguments -join ' ') timed out."
        }
        $output = $stdout.GetAwaiter().GetResult().Trim()
        $errors = $stderr.GetAwaiter().GetResult().Trim()
        if ($process.ExitCode -ne 0) {
            throw "$program $($arguments -join ' ') failed ($($process.ExitCode)): $output $errors"
        }
        return $output
    }
    finally { $process.Dispose() }
}

function Invoke-Ui {
    param($Context, [Parameter(ValueFromRemainingArguments)][string[]] $Arguments)
    $command = $Arguments[0]
    $target = [string]$Context.Window
    if (!$target) { throw "No owned window for UI action '$command'." }
    $hwnd = [IntPtr][long]$Context.Window
    $owner = [MagickCropDesktop]::Owner($hwnd)
    if (!$owner -or !($Context.Processes | Where-Object { !$_.HasExited -and $_.Id -eq $owner })) {
        throw "Window $target does not belong to a live process started by this test."
    }
    if ($command -in @('click', 'drag', 'send-keys')) {
        if (![MagickCropDesktop]::IsInputDesktopAvailable()) { throw 'The Windows input desktop is locked or unavailable.' }
        if ([MagickCropDesktop]::GetForegroundWindow() -ne $hwnd) {
            $null = [MagickCropDesktop]::SetForegroundWindow($hwnd)
        }
        if ([MagickCropDesktop]::GetForegroundWindow() -ne $hwnd) {
            throw "Could not focus owned window $target. Do not use the test desktop while the suite runs."
        }
    }
    $argsToRun = @('ui') + $Arguments + @('-w', $target, '--json')
    Invoke-BoundedNative $winapp $argsToRun ($TimeoutSeconds + 15) | ConvertFrom-Json -Depth 100
}

function Start-Target($Context, [string[]] $Paths = @()) {
    $start = [Diagnostics.ProcessStartInfo]::new($exe)
    $start.UseShellExecute = $false
    $start.WorkingDirectory = Split-Path -Parent $exe
    $start.Environment['MAGICKCROP_PROFILE_ROOT'] = $Context.Profile
    $start.Environment['MAGICKCROP_WORKSPACE_PREVIEW'] = '1'
    $start.Environment['TEMP'] = $start.Environment['TMP'] = $Context.Scratch
    foreach ($path in $Paths) { $start.ArgumentList.Add($path) }
    $process = [Diagnostics.Process]::Start($start)
    $Context.Processes.Add($process)
    return $process
}

function Wait-Until([string] $Description, [scriptblock] $Condition) {
    $limit = [Diagnostics.Stopwatch]::StartNew()
    do {
        $value = & $Condition
        if ($value) { return $value }
        Start-Sleep -Milliseconds 150
    } while ($limit.Elapsed.TotalSeconds -lt $TimeoutSeconds)
    throw "Timed out: $Description."
}

function Set-TargetWindow($Context, [Diagnostics.Process] $Process) {
    $Context.Window = Wait-Until "main HWND of owned process $($process.Id)" {
        $process.Refresh()
        if ($process.HasExited) { throw "The app exited ($($process.ExitCode)) before it showed a window." }
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) { $process.MainWindowHandle.ToInt64() }
    }
    $Context.Dpi = [MagickCropDesktop]::GetDpiForWindow([IntPtr]$Context.Window)
}

function Start-Workspace($Context, [string[]] $Paths = @()) {
    $process = Start-Target $Context $Paths
    Set-TargetWindow $Context $process
    Wait-Element $Context 'WorkspaceStatus'
    return $process
}

function Wait-Element($Context, [string] $Selector, [string] $Contains, [switch] $Gone, [string] $Type, [string] $Value) {
    $command = @('wait-for', $Selector, '--timeout', [string]($TimeoutSeconds * 1000))
    if ($Contains) { $command += @('--value', $Contains, '--contains') }
    elseif ($Value) { $command += @('--value', $Value) }
    if ($Gone) { $command += '--gone' }
    if ($Type) { $command += @('--type', $Type) }
    $null = Invoke-Ui $Context @command
}

function Invoke-Element($Context, [string] $Selector) {
    Wait-Element $Context $Selector
    $null = Invoke-Ui $Context invoke $Selector
}

function Send-Keys($Context, [string] $Keys) {
    $null = Invoke-Ui $Context send-keys $Keys --via send-input
}

function Get-UiProperty($Context, [string] $Selector, [string] $Property) {
    $result = Invoke-Ui $Context get-property $Selector --property $Property
    return $result.properties.$Property
}

function Get-UiElement($Context, [string] $Selector, [string] $Type) {
    $argsToRun = @('get-property', $Selector, '--property', 'Name')
    if ($Type) { $argsToRun += @('--type', $Type) }
    (Invoke-Ui $Context @argsToRun).element
}

function Get-WindowBounds($Context) {
    (Invoke-Ui $Context inspect --depth 0).windows[0].elements[0]
}

function Assert-Visible($Context, [string] $Selector, [string] $Name, $Within, [string] $Type) {
    $element = Get-UiElement $Context $Selector $Type
    $accessibleName = $element.PSObject.Properties['name']?.Value
    if ($Name) { Assert-Equal $accessibleName $Name "$Selector accessible name" }
    if (!$accessibleName -or $element.isOffscreen -or $element.width -le 0 -or $element.height -le 0) {
        throw "'$Selector' did not expose a readable, visible element."
    }
    if ($Within -and ($element.x -lt $Within.x -or $element.y -lt $Within.y -or
            $element.x + $element.width -gt $Within.x + $Within.width -or
            $element.y + $element.height -gt $Within.y + $Within.height)) {
        throw "'$Selector' is not contained in its window."
    }
    return $element
}

function Get-Point($Bounds, [double] $X, [double] $Y) {
    '{0},{1}' -f [int]($Bounds.x + $X * $Bounds.width), [int]($Bounds.y + $Y * $Bounds.height)
}

function Wait-OwnedWindow($Context, [Diagnostics.Process] $Process, [string] $ClassName, [string] $Title) {
    Wait-Until "owned dialog ($ClassName $Title) in process $($Process.Id)" {
        $windows = Invoke-BoundedNative $winapp @('ui', 'list-windows', '-a', [string]$Process.Id, '--json') | ConvertFrom-Json
        $windows | Where-Object {
            $_.processId -eq $Process.Id -and $_.ownerHwnd -eq $Context.Window -and
            (!$ClassName -or $_.className -eq $ClassName) -and (!$Title -or $_.title -eq $Title)
        } | Select-Object -First 1
    }
}

# WPF popups are separate windows owned by the main one. Keys sent by this harness always go to
# the main window, which takes focus from an open popup, so invoke popup content through UIA.
function Invoke-PopupElement($Context, [Diagnostics.Process] $Process, [string] $Selector, [string] $Type) {
    $main = $Context.Window
    $typeArgs = if ($Type) { @('--type', $Type) } else { @() }
    try {
        $null = Wait-Until "an owned popup containing '$Selector'" {
            $windows = Invoke-BoundedNative $winapp @('ui', 'list-windows', '-a', [string]$Process.Id, '--json') | ConvertFrom-Json
            foreach ($window in @($windows | Where-Object { $_.processId -eq $Process.Id -and $_.ownerHwnd -eq $main })) {
                $Context.Window = $window.hwnd
                try {
                    $null = Invoke-Ui $Context get-property $Selector @typeArgs --property Name
                    return $true
                }
                catch { $Context.Window = $main }
            }
            $false
        }
        $null = Invoke-Ui $Context invoke $Selector @typeArgs
    }
    finally { $Context.Window = $main }
}

function Set-FilePickerPath($Context, [Diagnostics.Process] $Process, [string] $Path, [switch] $Save) {
    $dialog = Wait-OwnedWindow $Context $Process '#32770'
    $main = $Context.Window
    $Context.Window = $dialog.hwnd
    try {
        [string[]]$fieldArgs = if ($Save) { @('1001', '--root', 'FileNameControlHost') } else { @('1148') }
        $null = Invoke-Ui $Context wait-for @fieldArgs --type Edit --timeout ([string]($TimeoutSeconds * 1000))
        $field = (Invoke-Ui $Context get-property @fieldArgs --type Edit --property Name).element.selector
        $null = Invoke-Ui $Context set-value $field $Path
        $null = Invoke-Ui $Context send-keys enter --target $field --via send-input
        $null = Wait-Until 'file picker to close' { ![MagickCropDesktop]::Owner([IntPtr][long]$dialog.hwnd) }
    }
    catch {
        Save-FailureArtifacts $Context 'picker'
        throw
    }
    finally { $Context.Window = $main }
}

function Assert-Equal($Actual, $Expected, [string] $Description) {
    if ($Actual -cne $Expected) { throw "${Description}: expected '$Expected', got '$Actual'." }
}

function Save-Screenshot($Context, [string] $Name, [string] $Selector) {
    $path = Join-Path $Context.Folder "$Name.png"
    $command = @('screenshot')
    if ($Selector) { $command += $Selector }
    $null = Invoke-Ui $Context @command --output $path
    if (!(Test-Path -LiteralPath $path -PathType Leaf)) { throw "Screenshot was not written: $path" }
}

function Save-FailureArtifacts($Context, [string] $Name) {
    try { Save-Screenshot $Context $Name } catch { Write-Warning "Failure screenshot: $_" }
    try {
        Invoke-Ui $Context inspect --depth 16 | ConvertTo-Json -Depth 100 |
            Set-Content -LiteralPath (Join-Path $Context.Folder "$Name-uia.json")
    }
    catch { Write-Warning "Failure UI tree: $_" }
}

function Get-Luminance([Drawing.Color] $Color) {
    $channels = foreach ($component in @($Color.R, $Color.G, $Color.B)) {
        $value = $component / 255.0
        if ($value -le 0.04045) { $value / 12.92 }
        else { [math]::Pow(($value + 0.055) / 1.055, 2.4) }
    }
    0.2126 * $channels[0] + 0.7152 * $channels[1] + 0.0722 * $channels[2]
}

function Assert-TextContrast($Context, [string] $Selector) {
    Save-Screenshot $Context $Selector $Selector
    $bitmap = [Drawing.Bitmap]::new((Join-Path $Context.Folder "$Selector.png"))
    try {
        $colors = @{}
        for ($y = 0; $y -lt $bitmap.Height; $y++) {
            for ($x = 0; $x -lt $bitmap.Width; $x++) {
                $argb = $bitmap.GetPixel($x, $y).ToArgb()
                if (!$colors.ContainsKey($argb)) { $colors[$argb] = 0 }
                $colors[$argb]++
            }
        }
        # Only use this for text on a solid background. Ignore sparse antialiasing and edge pixels.
        $background = $colors.GetEnumerator() | Sort-Object Value -Descending | Select-Object -First 1
        $base = Get-Luminance ([Drawing.Color]::FromArgb($background.Key))
        $inkPixels = 0
        $best = 1.0
        foreach ($entry in $colors.GetEnumerator()) {
            $ink = Get-Luminance ([Drawing.Color]::FromArgb($entry.Key))
            $ratio = ([math]::Max($ink, $base) + 0.05) / ([math]::Min($ink, $base) + 0.05)
            if ($entry.Value -ge 5) { $best = [math]::Max($best, $ratio) }
            if ($ratio -ge 4.5) { $inkPixels += $entry.Value }
        }
        if ($best -lt 4.5 -or $inkPixels -lt 20) {
            throw ('{0}: expected visible text at 4.5:1 or better, found {1:N2}:1 and {2} qualifying pixels.' -f $Selector, $best, $inkPixels)
        }
        [pscustomobject]@{ selector = $Selector; contrast = [math]::Round($best, 2); inkPixels = $inkPixels }
    }
    finally { $bitmap.Dispose() }
}

function Get-DesktopTheme {
    if ([System.Windows.Forms.SystemInformation]::HighContrast) { return 'HighContrast' }
    $light = Get-ItemPropertyValue 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize' AppsUseLightTheme -ErrorAction SilentlyContinue
    if ($light -eq 0) { return 'Dark' }
    return 'Light'
}

function Write-JUnit([string] $Path, [object[]] $Results) {
    $xml = [Xml.XmlWriter]::Create($Path, [Xml.XmlWriterSettings]@{ Indent = $true })
    try {
        $xml.WriteStartElement('testsuite')
        $xml.WriteAttributeString('name', 'MagickCrop Desktop')
        $xml.WriteAttributeString('tests', [string]$Results.Count)
        $xml.WriteAttributeString('failures', [string]@($Results | Where-Object outcome -EQ 'fail').Count)
        foreach ($result in $Results) {
            $xml.WriteStartElement('testcase')
            $xml.WriteAttributeString('classname', $result.suite)
            $xml.WriteAttributeString('name', $result.name)
            $xml.WriteAttributeString('time', $result.seconds.ToString([Globalization.CultureInfo]::InvariantCulture))
            if ($result.details) { $xml.WriteElementString('failure', $result.details) }
            $xml.WriteElementString('system-out', $result.artifacts)
            $xml.WriteEndElement()
        }
        $xml.WriteEndElement()
    }
    finally { $xml.Dispose() }
}
