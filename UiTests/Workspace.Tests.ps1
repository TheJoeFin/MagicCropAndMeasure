function Open-Png($Context) {
    $path = Join-Path $Context.Fixture 'calibration-source.png'
    $process = Start-Workspace $Context @($path)
    Wait-Element $Context 'WorkspaceStatus' -Contains '320 x 240 px'
    return $process
}

function Forward-File($Context, [string] $File) {
    $forwarder = Start-Target $Context @((Join-Path $Context.Fixture $File))
    if (!$forwarder.WaitForExit($TimeoutSeconds * 1000)) { throw "Warm activation did not exit for '$File'." }
    Assert-Equal $forwarder.ExitCode 0 "Warm activation for '$File'"
}

function Add-Distance($Context) {
    Send-Keys $Context 'vk=0x44'
    Wait-Element $Context 'WorkspaceStatus' -Contains '|  Distance'
    $image = Assert-Visible $Context 'MainImage' 'Document image'
    $null = Invoke-Ui $Context drag (Get-Point $image 0.25 0.35) (Get-Point $image 0.60 0.35)
    Wait-Element $Context 'MeasurementSummary' -Contains '1 measurement'
}

function Read-McmMeasurements([string] $Path) {
    $archive = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        foreach ($entry in @('metadata.json', 'image.jpg', 'measurements.json')) {
            if (!$archive.GetEntry($entry) -or $archive.GetEntry($entry).Length -le 0) {
                throw "'$Path' has no nonempty '$entry' entry."
            }
        }
        $reader = [IO.StreamReader]::new($archive.GetEntry('measurements.json').Open())
        try { $reader.ReadToEnd() | ConvertFrom-Json }
        finally { $reader.Dispose() }
    }
    finally { $archive.Dispose() }
}

function Close-Workspace($Context, [Diagnostics.Process] $Process) {
    if (!$Process.CloseMainWindow() -or !$Process.WaitForExit($TimeoutSeconds * 1000)) {
        throw 'The workspace did not close normally.'
    }
    Assert-Equal $Process.ExitCode 0 'Workspace exit'
    $Context.Window = $null
}

function Wait-ExportFile([string] $Path) {
    $null = Wait-Until "completed export '$Path'" {
        if (!(Test-Path -LiteralPath $Path -PathType Leaf)) { return $false }
        try { $stream = [IO.File]::Open($Path, 'Open', 'Read', 'None') }
        catch [IO.IOException] { return $false }
        try { $stream.Length -gt 0 } finally { $stream.Dispose() }
    }
}

$cases = @(
    @{ Suite = 'Appearance'; Name = 'welcome-and-minimum-width'; Run = {
        param($c)
        $null = Start-Workspace $c
        Wait-Element $c 'WorkspaceStatus' -Contains 'No document'
        $window = Get-WindowBounds $c
        $heading = Assert-Visible $c 'WelcomeHeading' 'Open an image or project' $window
        $instructions = Assert-Visible $c 'WelcomeInstructions' 'Drop a file here or choose a source.' $window
        $open = Assert-Visible $c 'WelcomeOpen' 'Open...' $window
        $sample = Assert-Visible $c 'WelcomeSample' 'Sample' $window
        if ($heading.y + $heading.height -gt $instructions.y -or $instructions.y + $instructions.height -gt $open.y -or
            ($open.y -eq $sample.y -and $open.x + $open.width -gt $sample.x)) {
            throw 'The welcome heading, instructions or actions overlap.'
        }
        $reading = @(Assert-TextContrast $c 'WelcomeHeading'; Assert-TextContrast $c 'WelcomeInstructions')
        Save-Screenshot $c 'welcome'

        Invoke-Element $c 'WelcomeSample'
        Wait-Element $c 'WorkspaceFeedback' -Contains 'Opened LetterPaperTest'
        [MagickCropDesktop]::Resize([IntPtr][long]$c.Window, [int](460 * $c.Dpi / 96), [int](480 * $c.Dpi / 96))
        $window = Wait-Until 'the workspace to reach its minimum width' {
            $bounds = Get-WindowBounds $c
            if ([math]::Abs($bounds.width * 96.0 / $c.Dpi - 460) -le 2) { $bounds }
        }
        $file = Assert-Visible $c 'FileMenu' 'File' $window
        $view = Assert-Visible $c 'ViewMenu' 'View' $window
        if ($file.x + $file.width -gt $view.x) { throw 'The minimum-width command headings overlap.' }
        $rail = Assert-Visible $c 'ShapesRail' 'Shapes and guides, more choices' $window
        $null = Invoke-Ui $c click --at (Get-Point $rail 0.91 0.5)
        Wait-Element $c 'AngleRailChoice'
        $null = Assert-Visible $c 'AngleRailChoice' 'Angle'
        Save-Screenshot $c 'shapes-flyout'
        Invoke-Element $c 'AngleRailChoice'
        Wait-Element $c 'WorkspaceStatus' -Contains '|  Angle'
        Wait-Element $c 'ActiveToolTitle' -Contains 'Angle'
        $hint = Assert-Visible $c 'ActiveToolHint' 'Drag the first leg, then click to place the second.' $window
        if ($hint.width * 96.0 / $c.Dpi -lt 200) { throw 'The angle instructions are truncated despite available space.' }
        $reading += Assert-TextContrast $c 'ActiveToolHint'
        $reading | ConvertTo-Json -AsArray | Set-Content -LiteralPath "$($c.Folder)\contrast.json"
        Send-Keys $c 'vk=0x48'
        Wait-Element $c 'WorkspaceStatus' -Contains '|  Pan'
        $null = Invoke-Ui $c click --at (Get-Point $rail 0.35 0.5)
        Wait-Element $c 'WorkspaceStatus' -Contains '|  Angle'
        Save-Screenshot $c 'minimum-width'
    } }

    @{ Suite = 'Documents'; Name = 'picker-warm-activation-and-recents'; Run = {
        param($c)
        $process = Start-Workspace $c
        Send-Keys $c 'ctrl+o'
        $image = Join-Path $c.Fixture 'calibration-source.png'
        $hashBefore = (Get-FileHash -LiteralPath $image).Hash
        Set-FilePickerPath $c $process $image
        Wait-Element $c 'WorkspaceStatus' -Contains '320 x 240 px'
        Forward-File $c 'legacy-defaults.mcm'
        Wait-Element $c 'WorkspaceFeedback' -Contains 'Opened legacy-defaults'
        Wait-Element $c 'MeasurementSummary' -Contains '1 measurement'
        Forward-File $c 'calibration-source.png'
        Wait-Element $c 'MeasurementSummary' -Contains 'No measurements or guides'
        Send-Keys $c 'ctrl+w'
        Wait-Element $c 'MeasurementSummary' -Contains '1 measurement'
        Send-Keys $c 'ctrl+w'
        Wait-Element $c 'WorkspaceStatus' -Contains 'No document'
        Wait-Element $c 'Remove calibration-source.png from list'
        $recent = Join-Path $c.Profile 'Workspace\Recent'
        $null = Wait-Until 'both recent thumbnails in the isolated profile' {
            @(Get-ChildItem -LiteralPath $recent -Filter '*.png' -File).Count -eq 2
        }
        Invoke-Element $c 'Remove calibration-source.png from list'
        Wait-Element $c 'Remove calibration-source.png from list' -Gone
        Wait-Element $c 'Remove legacy-defaults.mcm from list'
        Assert-Equal (Get-FileHash -LiteralPath $image).Hash $hashBefore 'Removing a recent preserves the original image'
        Close-Workspace $c $process
        if (!(Test-Path -LiteralPath "$($c.Profile)\Workspace\layout-v1.xml" -PathType Leaf)) {
            throw 'Normal exit did not write the layout under the isolated profile.'
        }
        $process = Start-Workspace $c
        Wait-Element $c 'Remove legacy-defaults.mcm from list'
        Wait-Element $c 'Remove calibration-source.png from list' -Gone
        Save-Screenshot $c 'recents-after-restart'
        Close-Workspace $c $process
    } }

    @{ Suite = 'Documents'; Name = 'bad-project-and-notice'; Run = {
        param($c)
        $null = Open-Png $c
        Set-Content -LiteralPath "$($c.Fixture)\broken.mcm" -Value 'not a ZIP file'
        Forward-File $c 'broken.mcm'
        Wait-Element $c 'WorkspaceNotice' -Contains "Could not open 'broken.mcm'"
        $null = Assert-Visible $c 'WorkspaceNotice'
        Save-Screenshot $c 'corrupt-project'
        Invoke-Element $c 'Dismiss notice'
        Wait-Element $c 'Dismiss notice' -Gone
        Wait-Element $c 'WorkspaceStatus' -Contains '320 x 240 px'
        $null = Assert-Visible $c 'MainImage' 'Document image'
    } }

    @{ Suite = 'Editing'; Name = 'distance-undo-redo-calibration-and-save'; Run = {
        param($c)
        $process = Open-Png $c
        Wait-Element $c 'MeasurementSummary' -Contains 'No measurements or guides'
        Add-Distance $c
        Wait-Element $c 'DistanceTextBlock' -Contains 'pixels'
        Assert-Equal ([bool]::Parse((Get-UiProperty $c 'UndoShortcut' 'IsEnabled'))) $true 'Undo after drawing'
        Send-Keys $c 'ctrl+z'
        Wait-Element $c 'MeasurementSummary' -Contains 'No measurements or guides'
        Assert-Equal ([bool]::Parse((Get-UiProperty $c 'RedoShortcut' 'IsEnabled'))) $true 'Redo after undoing'
        Send-Keys $c 'ctrl+shift+z'
        Wait-Element $c 'MeasurementSummary' -Contains '1 measurement'

        Invoke-Element $c 'SetImageScaleButton'
        Wait-Element $c 'CalibrationInstructions'
        $window = Get-WindowBounds $c
        $null = Assert-Visible $c 'CalibrationInstructions' "Enter the image's real-world width or height, then choose a unit." $window
        Save-Screenshot $c 'calibration'
        $null = Invoke-Ui $c click 'CalibrationWidth'
        Send-Keys $c 'ctrl+a 160'
        $null = Invoke-Ui $c click 'CalibrationUnits'
        Send-Keys $c 'ctrl+a mm'
        $null = Assert-Visible $c 'PrimaryButton' 'Apply'
        Invoke-Element $c 'PrimaryButton'
        Wait-Element $c 'CalibrationInstructions' -Gone
        Wait-Element $c 'WorkspaceStatus' -Contains 'mm/px'
        Wait-Element $c 'DistanceTextBlock' -Contains 'mm'

        Send-Keys $c 'vk=0x54'
        Wait-Element $c 'WorkspaceStatus' -Contains '|  Markup text'
        $image = Get-UiElement $c 'MainImage'
        $null = Invoke-Ui $c click --at (Get-Point $image 0.36 0.65)
        Wait-Element $c 'EditBox'
        Send-Keys $c 'ctrl+a'
        # Virtual keys make this exercise shortcut arbitration, not just programmatic text entry.
        Send-Keys $c 'vk=0x44 vk=0x50 vk=0x52 vk=0x56'
        Wait-Element $c 'EditBox' -Contains 'dprv'
        Wait-Element $c 'WorkspaceStatus' -Contains '|  Markup text'
        Send-Keys $c 'enter'
        Wait-Element $c 'EditBox' -Gone

        Send-Keys $c 'ctrl+s'
        $saved = Join-Path $c.Fixture 'desktop-save.mcm'
        Set-FilePickerPath $c $process $saved -Save
        Wait-Element $c 'WorkspaceFeedback' -Contains 'Saved desktop-save.mcm'
        $measurements = Read-McmMeasurements $saved
        Assert-Equal $measurements.DistanceMeasurements.Count 1 'Saved measurement count'
        Assert-Equal $measurements.GlobalUnits 'mm' 'Saved calibration units'
        Assert-Equal $measurements.MarkupTexts.Count 1 'Saved annotation count'
        Assert-Equal $measurements.MarkupTexts[0].Text 'dprv' 'Saved annotation text'
        $line = $measurements.DistanceMeasurements[0]
        $distance = ($line.EndPosition.X - $line.StartPosition.X) * $measurements.GlobalScaleFactor
        if ([math]::Abs($distance - 56) -gt 3) { throw "Expected a 56 mm distance (35% of 160 mm), got $distance mm." }
        Save-Screenshot $c 'saved-edit'
        Send-Keys $c 'ctrl+w'
        Wait-Element $c 'WorkspaceStatus' -Contains 'No document'
        Forward-File $c 'desktop-save.mcm'
        Wait-Element $c 'WorkspaceStatus' -Contains 'mm/px'
        Wait-Element $c 'MeasurementSummary' -Contains '1 measurement'
        Wait-Element $c 'dprv'
    } }

    @{ Suite = 'Editing'; Name = 'native-image-export'; Run = {
        param($c)
        $process = Open-Png $c
        Add-Distance $c
        Send-Keys $c 'ctrl+e'
        $options = Wait-OwnedWindow $c $process -Title 'Save Options'
        $main = $c.Window
        $c.Window = $options.hwnd
        try {
            $bounds = Get-WindowBounds $c
            $null = Assert-Visible $c 'FormatComboBox' 'Save Format' $bounds
            $null = Assert-Visible $c 'IncludeMeasurementsCheckBox' 'Include measurements' $bounds
            $null = Invoke-Ui $c click 'IncludeMeasurementsCheckBox'
            $null = Wait-Until 'an available export size estimate' {
                (Get-UiProperty $c 'EstimatedSizeText' 'Name') -match 'Estimated file size: [\d.,]+ (B|KB|MB)'
            }
            Save-Screenshot $c 'export-options'
            Invoke-Element $c 'SaveButton'
        }
        catch {
            Save-FailureArtifacts $c 'export-dialog'
            throw
        }
        finally { $c.Window = $main }
        $destination = Join-Path $c.Fixture 'desktop-export.png'
        Set-FilePickerPath $c $process $destination -Save
        Wait-ExportFile $destination
        $image = [Drawing.Bitmap]::new($destination)
        $original = $null
        try {
            Assert-Equal $image.RawFormat.Guid ([Drawing.Imaging.ImageFormat]::Png.Guid) 'Export format'
            Assert-Equal $image.Width 320 'Export width'
            Assert-Equal $image.Height 240 'Export height'
            $original = [Drawing.Bitmap]::new((Join-Path $c.Fixture 'calibration-source.png'))
            $ink = 0
            # Sample the middle of the dragged line, away from its handles and the distance label.
            for ($y = 81; $y -le 87; $y++) {
                for ($x = 96; $x -le 172; $x++) {
                    $before = $original.GetPixel($x, $y)
                    $after = $image.GetPixel($x, $y)
                    $difference = [math]::Abs($before.R - $after.R) + [math]::Abs($before.G - $after.G) +
                        [math]::Abs($before.B - $after.B)
                    if ($difference -ge 80) { $ink++ }
                }
            }
            if ($ink -lt 12) { throw 'The exported PNG is missing the distance overlay at the drawn position.' }
            Assert-Equal ($image.GetPixel(300, 220).ToArgb()) ($original.GetPixel(300, 220).ToArgb()) 'Image outside the overlay'
        }
        finally {
            if ($original) { $original.Dispose() }
            $image.Dispose()
        }
        Wait-Element $c 'MeasurementSummary' -Contains '1 measurement'
    } }

    @{ Suite = 'Editing'; Name = 'cancel-export-then-save-jpeg'; Run = {
        param($c)
        $process = Open-Png $c
        $source = Join-Path $c.Fixture 'calibration-source.png'
        $hashBefore = (Get-FileHash -LiteralPath $source).Hash
        $main = $c.Window
        foreach ($attempt in @('options-cancel', 'picker-cancel', 'jpeg')) {
            Send-Keys $c 'ctrl+e'
            $options = Wait-OwnedWindow $c $process -Title 'Save Options'
            $c.Window = $options.hwnd
            try {
                if ($attempt -eq 'options-cancel') {
                    Invoke-Element $c 'CancelButton'
                }
                else {
                    if ($attempt -eq 'jpeg') {
                        $null = Invoke-Ui $c click 'FormatComboBox'
                        Send-Keys $c 'home down enter'
                        Wait-Element $c 'QualityValueText' -Contains '90%'
                        Save-Screenshot $c 'jpeg-options'
                    }
                    Invoke-Element $c 'SaveButton'
                }
            }
            catch {
                Save-FailureArtifacts $c "export-$attempt"
                throw
            }
            finally { $c.Window = $main }
            $null = Wait-Until 'save options to close' { ![MagickCropDesktop]::Owner([IntPtr][long]$options.hwnd) }

            if ($attempt -eq 'picker-cancel') {
                $picker = Wait-OwnedWindow $c $process '#32770'
                $c.Window = $picker.hwnd
                try { Send-Keys $c 'esc' }
                finally { $c.Window = $main }
                $null = Wait-Until 'canceled picker to close' { ![MagickCropDesktop]::Owner([IntPtr][long]$picker.hwnd) }
            }
            if ($attempt -ne 'jpeg') {
                $null = Wait-Until 'export command to be ready again' {
                    [bool]::Parse((Get-UiProperty $c 'ExportShortcut' 'IsEnabled'))
                }
                Assert-Equal @(Get-ChildItem -LiteralPath $c.Fixture -File).Count 3 "No new file after $attempt"
            }
        }

        $destination = Join-Path $c.Fixture 'desktop-export.jpg'
        Set-FilePickerPath $c $process $destination -Save
        Wait-ExportFile $destination
        $image = [Drawing.Bitmap]::new($destination)
        try {
            Assert-Equal $image.RawFormat.Guid ([Drawing.Imaging.ImageFormat]::Jpeg.Guid) 'JPEG encoder'
            Assert-Equal $image.Width 320 'JPEG width'
            Assert-Equal $image.Height 240 'JPEG height'
        }
        finally { $image.Dispose() }
        Assert-Equal (Get-FileHash -LiteralPath $source).Hash $hashBefore 'Export preserves the source'
    } }

    @{ Suite = 'Documents'; Name = 'cancel-exit-and-close-all'; Run = {
        param($c)
        $process = Start-Workspace $c @((Join-Path $c.Fixture 'calibration-v1.mcm'))
        Wait-Element $c 'WorkspaceFeedback' -Contains 'Opened calibration-v1'
        Wait-Element $c 'WorkspaceStatus' -Contains '640 x 360 px'
        Forward-File $c 'calibration-source.png'
        Wait-Element $c 'WorkspaceStatus' -Contains '320 x 240 px'
        Add-Distance $c

        if (!$process.CloseMainWindow()) { throw 'Could not request a real window close.' }
        Wait-Element $c 'CloseButton' -Contains 'Cancel'
        $null = Assert-Visible $c 'Save changes?' 'Save changes?' -Type Text
        $null = Assert-Visible $c 'Save changes to calibration-source before closing?' '' -Type Text
        Save-Screenshot $c 'cancel-window-exit'
        Invoke-Element $c 'CloseButton'
        Wait-Element $c 'CloseButton' -Gone
        Send-Keys $c 'ctrl+tab'
        Wait-Element $c 'WorkspaceStatus' -Contains '640 x 360 px'
        Assert-Equal ([bool]::Parse((Get-UiProperty $c 'UndoShortcut' 'IsEnabled'))) $false 'Unedited calibrated project after tab switching'
        Send-Keys $c 'ctrl+tab'
        Wait-Element $c 'WorkspaceStatus' -Contains '320 x 240 px'
        Wait-Element $c 'MeasurementSummary' -Contains '1 measurement'

        Send-Keys $c 'ctrl+shift+w'
        Wait-Element $c 'CloseButton' -Contains 'Cancel'
        $null = Assert-Visible $c 'Save changes to calibration-source before closing?' '' -Type Text
        Invoke-Element $c 'CloseButton'
        Wait-Element $c 'CloseButton' -Gone
        Wait-Element $c 'WorkspaceStatus' -Contains '320 x 240 px'
        Wait-Element $c 'MeasurementSummary' -Contains '1 measurement'
        # A single close now returns to Welcome only if Close All removed the approved clean tab.
        Send-Keys $c 'ctrl+w'
        Wait-Element $c 'SecondaryButton' -Contains 'Discard'
        Invoke-Element $c 'SecondaryButton'
        Wait-Element $c 'WorkspaceStatus' -Contains 'No document'
        $null = Assert-Visible $c 'WelcomeHeading' 'Open an image or project'
    } }

    @{ Suite = 'Recovery'; Name = 'restore-after-owned-process-termination'; Run = {
        param($c)
        $process = Open-Png $c
        $original = Join-Path $c.Fixture 'calibration-source.png'
        $hashBefore = (Get-FileHash -LiteralPath $original).Hash
        Add-Distance $c
        $recovery = Wait-Until 'an atomic autosave in the isolated recovery directory' {
            $directory = Join-Path $c.Profile 'Workspace\Recovery'
            if (Test-Path -LiteralPath $directory -PathType Container) {
                Get-ChildItem -LiteralPath $directory -Recurse -Filter '*.mcm' -File | Select-Object -First 1
            }
        }
        Assert-Equal (Read-McmMeasurements $recovery.FullName).DistanceMeasurements.Count 1 'Measurement in autosave'
        $process.Kill()
        if (!$process.WaitForExit(5000)) { throw 'Could not stop the owned process to exercise recovery.' }
        $c.Window = $null

        $process = Start-Workspace $c
        Wait-Element $c 'PrimaryButton' -Contains 'Restore all'
        $null = Assert-Visible $c 'Restore 1 unsaved document?' 'Restore 1 unsaved document?' -Type Text
        Save-Screenshot $c 'recovery-offer'
        Invoke-Element $c 'PrimaryButton'
        Wait-Element $c 'WorkspaceStatus' -Contains '320 x 240 px'
        Wait-Element $c 'MeasurementSummary' -Contains '1 measurement'
        Assert-Equal (Get-FileHash -LiteralPath $original).Hash $hashBefore 'Recovery preserves the original image'
        Send-Keys $c 'ctrl+s'
        $destination = Join-Path $c.Fixture 'restored.mcm'
        Set-FilePickerPath $c $process $destination -Save
        Wait-Element $c 'WorkspaceFeedback' -Contains 'Saved restored.mcm'
        Assert-Equal (Read-McmMeasurements $destination).DistanceMeasurements.Count 1 'Measurement in the saved recovered project'
        if (Test-Path -LiteralPath $recovery.FullName) { throw 'Saving a recovered tab did not consume its old recovery copy.' }
        Close-Workspace $c $process
    } }

    @{ Suite = 'Recovery'; Name = 'defer-choose-and-confirm-discard'; Run = {
        param($c)
        $directory = (New-Item -ItemType Directory -Path (Join-Path $c.Profile 'Workspace\Recovery') -Force).FullName
        $chosen = Join-Path $directory 'chosen.mcm'
        $unselected = Join-Path $directory 'unselected.mcm'
        $source = Join-Path $c.Fixture 'calibration-v1.mcm'
        Copy-Item -LiteralPath $source -Destination $chosen
        Copy-Item -LiteralPath (Join-Path $c.Fixture 'legacy-defaults.mcm') -Destination $unselected
        $sourceHash = (Get-FileHash -LiteralPath $source).Hash
        $unselectedHash = (Get-FileHash -LiteralPath $unselected).Hash

        $process = Start-Workspace $c
        Wait-Element $c 'Restore 2 unsaved documents?' -Type Text
        Wait-Element $c 'CloseButton' -Contains 'Not now'
        Invoke-Element $c 'CloseButton'
        Wait-Element $c 'Restore 2 unsaved documents?' -Type Text -Gone
        Wait-Element $c 'WorkspaceStatus' -Contains 'No document'
        Assert-Equal (Get-FileHash -LiteralPath $chosen).Hash $sourceHash 'Deferring preserves the chosen copy'
        Assert-Equal (Get-FileHash -LiteralPath $unselected).Hash $unselectedHash 'Deferring preserves the other copy'
        Close-Workspace $c $process

        $process = Start-Workspace $c
        Wait-Element $c 'SecondaryButton' -Contains 'Choose'
        Invoke-Element $c 'SecondaryButton'
        Wait-Element $c 'Choose documents to restore' -Type Text
        Wait-Element $c 'PrimaryButton' -Contains 'Restore selected'
        Invoke-Element $c 'PrimaryButton'
        Wait-Element $c 'Select at least one document to restore, or choose Cancel.' -Type Text
        Wait-Element $c 'Choose documents to restore' -Type Text
        $null = Invoke-Ui $c click 'calibration-source.png' --type ListItem
        Invoke-Element $c 'PrimaryButton'
        Wait-Element $c 'WorkspaceStatus' -Contains '640 x 360 px'
        Wait-Element $c 'WorkspaceStatus' -Contains 'mm/px'
        Send-Keys $c 'ctrl+s'
        $destination = Join-Path $c.Fixture 'chosen-restored.mcm'
        Set-FilePickerPath $c $process $destination -Save
        Wait-Element $c 'WorkspaceFeedback' -Contains 'Saved chosen-restored.mcm'
        $measurements = Read-McmMeasurements $destination
        Assert-Equal $measurements.GlobalUnits 'mm' 'Selected calibration survives recovery'
        Assert-Equal $measurements.DistanceMeasurements.Count 2 'Selected distance measurements survive recovery'
        Assert-Equal (Test-Path -LiteralPath $chosen) $false 'Saving consumes the selected recovery copy only'
        Assert-Equal (Get-FileHash -LiteralPath $unselected).Hash $unselectedHash 'Unselected recovery stays unchanged'
        Send-Keys $c 'ctrl+w'
        Wait-Element $c 'WorkspaceStatus' -Contains 'No document'
        Close-Workspace $c $process

        $process = Start-Workspace $c
        Wait-Element $c 'Restore 1 unsaved document?' -Type Text
        Invoke-Element $c 'Discard...'
        Wait-Element $c 'Discard recovered documents?' -Type Text
        Wait-Element $c 'CloseButton' -Contains 'Keep'
        Invoke-Element $c 'CloseButton'
        Wait-Element $c 'Discard recovered documents?' -Type Text -Gone
        Assert-Equal (Get-FileHash -LiteralPath $unselected).Hash $unselectedHash 'Canceling discard keeps the recovery'
        Close-Workspace $c $process

        $process = Start-Workspace $c
        Wait-Element $c 'Restore 1 unsaved document?' -Type Text
        Invoke-Element $c 'Discard...'
        Wait-Element $c 'Discard recovered documents?' -Type Text
        Invoke-Element $c 'PrimaryButton'
        Wait-Element $c 'WorkspaceFeedback' -Contains 'Discarded the recovered documents'
        Assert-Equal (Test-Path -LiteralPath $unselected) $false 'Confirmed discard removes the remaining recovery'
        Assert-Equal (Get-FileHash -LiteralPath $source).Hash $sourceHash 'Recovery actions preserve the source project'
        Close-Workspace $c $process
    } }
)
