function Select-RailTool($Context, [string] $Group, [string] $Choice, [string] $Action, [string] $Label) {
    # A tall enough window unfolds the group into one-click tiles; otherwise the tool is in the group's flyout.
    $tile = try { Get-UiElement $Context "${Action}RailTile" } catch { $null }
    if ($tile -and !$tile.isOffscreen -and $tile.height -gt 0) {
        $null = Invoke-Ui $Context click --at (Get-Point $tile 0.5 0.5)
    }
    else {
        $rail = Assert-Visible $Context $Group
        $null = Invoke-Ui $Context click --at (Get-Point $rail 0.91 0.5)
        Invoke-Element $Context $Choice
    }
    Wait-Element $Context 'ActiveToolTitle' -Contains $Label
}

function Click-Image($Context, [double] $X, [double] $Y) {
    $image = Assert-Visible $Context 'MainImage' 'Document image'
    $null = Invoke-Ui $Context click --at (Get-Point $image $X $Y)
}

function Drag-Image($Context, [double] $StartX, [double] $StartY, [double] $EndX, [double] $EndY) {
    $image = Assert-Visible $Context 'MainImage' 'Document image'
    $null = Invoke-Ui $Context drag (Get-Point $image $StartX $StartY) (Get-Point $image $EndX $EndY)
}

function Save-EditorProject($Context, [Diagnostics.Process] $Process, [string] $Name) {
    $file = Join-Path $Context.Fixture $Name
    Send-Keys $Context 'ctrl+shift+s'
    Set-FilePickerPath $Context $Process $file -Save
    Wait-Element $Context 'WorkspaceFeedback' -Contains "Saved $Name"
    return $file
}

function Assert-Near([double] $Actual, [double] $Expected, [double] $Tolerance, [string] $Description) {
    if (![double]::IsFinite($Actual) -or [math]::Abs($Actual - $Expected) -gt $Tolerance) {
        throw "${Description}: expected $Expected +/- $Tolerance, got $Actual."
    }
}

function New-CropImage([string] $Path) {
    $bitmap = [Drawing.Bitmap]::new(320, 240)
    try {
        $graphics = [Drawing.Graphics]::FromImage($bitmap)
        try {
            $graphics.Clear([Drawing.Color]::FromArgb(13, 30, 18))
            $graphics.FillRectangle([Drawing.Brushes]::White, 70, 50, 180, 130)
            $graphics.FillRectangle([Drawing.Brushes]::Red, 136, 88, 48, 55)
        }
        finally { $graphics.Dispose() }
        $bitmap.Save($Path, [Drawing.Imaging.ImageFormat]::Png)
    }
    finally { $bitmap.Dispose() }
}

function Assert-CroppedRaster([string] $Path) {
    $archive = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $stream = $archive.GetEntry('image.jpg').Open()
        try {
            $raster = [Drawing.Bitmap]::new($stream)
            try {
                Assert-Near $raster.Width 180 6 'Detected crop width'
                Assert-Near $raster.Height 130 6 'Detected crop height'
                $landmark = $raster.GetPixel([int]($raster.Width / 2), [int]($raster.Height / 2))
                if ($landmark.R -lt 235 -or $landmark.G -gt 30 -or $landmark.B -gt 30) {
                    throw "The cropped image lost the red center landmark: $landmark."
                }
                $paper = $raster.GetPixel(12, 12)
                if ([math]::Min($paper.R, [math]::Min($paper.G, $paper.B)) -lt 235) {
                    throw "The crop did not start inside the white document: $paper."
                }
                return "$($raster.Width) x $($raster.Height) px"
            }
            finally { $raster.Dispose() }
        }
        finally { $stream.Dispose() }
    }
    finally { $archive.Dispose() }
}

function Assert-PerspectiveRaster([string] $Path) {
    $archive = [IO.Compression.ZipFile]::OpenRead($Path)
    try {
        $stream = $archive.GetEntry('image.jpg').Open()
        try {
            $raster = [Drawing.Bitmap]::new($stream)
            try {
                # The 180 x 130 sheet, corrected to the chosen 4:3 ratio and cropped to it.
                Assert-Near $raster.Width 180 6 'Corrected page width'
                Assert-Near $raster.Height ($raster.Width * 0.75) 3 'Corrected page height'
                $landmark = $raster.GetPixel([int]($raster.Width / 2), [int]($raster.Height / 2))
                if ($landmark.R -lt 235 -or $landmark.G -gt 30 -or $landmark.B -gt 30) {
                    throw "The corrected page lost the red center landmark: $landmark."
                }
                $paper = $raster.GetPixel(8, 8)
                if ([math]::Min($paper.R, [math]::Min($paper.G, $paper.B)) -lt 235) {
                    throw "The correction kept the background instead of the page: $paper."
                }
                return "$($raster.Width) x $($raster.Height) px"
            }
            finally { $raster.Dispose() }
        }
        finally { $stream.Dispose() }
    }
    finally { $archive.Dispose() }
}

$cases += @(
    @{ Suite = 'Transforms'; Name = 'detect-perspective-apply-with-enter'; Run = {
        param($c)
        $photo = Join-Path $c.Fixture 'perspective-source.png'
        New-CropImage $photo
        $process = Start-Workspace $c @($photo)
        Wait-Element $c 'WorkspaceStatus' -Contains '320 x 240 px'
        Select-RailTool $c 'TransformToolsRail' 'PerspectiveRailChoice' 'Perspective' 'Perspective'
        # A new profile has no default ratio, so the picker opens once before the outline is used.
        Invoke-Element $c 'Classic Landscape 4:3, 4 wide by 3 high'
        Invoke-Element $c 'PrimaryButton'
        Wait-Element $c 'PrimaryButton' -Gone
        # The detected sheet is already outlined and cropping is on, so Enter alone corrects it.
        Save-Screenshot $c 'perspective-outlined'
        Assert-Equal ([bool]::Parse((Get-UiProperty $c 'UndoShortcut' 'IsEnabled'))) $false 'Unapplied perspective'
        Send-Keys $c 'enter'
        Wait-Element $c 'ApplyTransformButton' -Gone
        $file = Save-EditorProject $c $process 'perspective.mcm'
        $dimensions = Assert-PerspectiveRaster $file
        Wait-Element $c 'WorkspaceStatus' -Contains $dimensions
    } }

    @{ Suite = 'Transforms'; Name = 'detect-crop-apply-and-save'; Run = {
        param($c)
        $photo = Join-Path $c.Fixture 'crop-source.png'
        New-CropImage $photo
        $sourceHash = (Get-FileHash -LiteralPath $photo).Hash
        $process = Start-Workspace $c @($photo)
        Wait-Element $c 'WorkspaceStatus' -Contains '320 x 240 px'
        Send-Keys $c 'vk=0x43'
        Wait-Element $c 'ActiveToolTitle' -Contains 'Crop'
        $null = Assert-Visible $c 'Candidates' 'Candidates'
        $null = Invoke-Ui $c click 'Candidates'
        # The candidates open in a popup window of their own; pick the best-ranked one there.
        Invoke-PopupElement $c $process 'Quad: 1' Button
        Wait-Element $c 'Candidates' -Gone
        Wait-Element $c 'WorkspaceStatus' -Contains '320 x 240 px'
        Assert-Equal ([bool]::Parse((Get-UiProperty $c 'UndoShortcut' 'IsEnabled'))) $false 'Unapplied crop'
        Invoke-Element $c 'ApplyCropButton'
        Wait-Element $c 'ApplyCropButton' -Gone
        $file = Save-EditorProject $c $process 'detected-crop.mcm'
        $dimensions = Assert-CroppedRaster $file
        Wait-Element $c 'WorkspaceStatus' -Contains $dimensions
        Send-Keys $c 'ctrl+z'
        Wait-Element $c 'WorkspaceStatus' -Contains '320 x 240 px'
        Send-Keys $c 'ctrl+y'
        Wait-Element $c 'WorkspaceStatus' -Contains $dimensions
        Assert-Equal (Get-FileHash -LiteralPath $photo).Hash $sourceHash 'Crop preserves its input'
    } }

    @{ Suite = 'Transforms'; Name = 'resize-preview-cancel-and-commit'; Run = {
        param($c)
        $process = Open-Png $c
        Select-RailTool $c 'TransformToolsRail' 'ResizeRailChoice' 'Resize' 'Resize'
        $null = Invoke-Ui $c click 'WidthTextBox'
        Send-Keys $c 'ctrl+a 160'
        Wait-Element $c 'HeightTextBox' -Contains '120'
        Invoke-Element $c 'CancelResizeButton'
        Wait-Element $c 'ApplyResizeButton' -Gone
        Wait-Element $c 'WorkspaceStatus' -Contains '320 x 240 px'
        Assert-Equal ([bool]::Parse((Get-UiProperty $c 'UndoShortcut' 'IsEnabled'))) $false 'Canceled resize'
        Select-RailTool $c 'TransformToolsRail' 'ResizeRailChoice' 'Resize' 'Resize'
        $null = Invoke-Ui $c click 'WidthTextBox'
        Send-Keys $c 'ctrl+a 160'
        Wait-Element $c 'HeightTextBox' -Contains '120'
        Invoke-Element $c 'ApplyResizeButton'
        Wait-Element $c 'ApplyResizeButton' -Gone
        Wait-Element $c 'WorkspaceStatus' -Contains '160 x 120 px'
        $file = Save-EditorProject $c $process 'resized.mcm'
        Send-Keys $c 'ctrl+w'
        Wait-Element $c 'WorkspaceStatus' -Contains 'No document'
        Forward-File $c ([IO.Path]::GetFileName($file))
        Wait-Element $c 'WorkspaceStatus' -Contains '160 x 120 px'
    } }

    @{ Suite = 'Transforms'; Name = 'precise-rotation-reset-cancel-apply-and-undo'; Run = {
        param($c)
        $null = Open-Png $c
        Select-RailTool $c 'TransformToolsRail' 'PreciseRotateRailChoice' 'PreciseRotate' 'Precise rotation'
        $null = Invoke-Ui $c click 'RotateAngleNumberBox'
        Send-Keys $c 'ctrl+a 30 tab'
        Wait-Element $c 'RotateAngleNumberBox' -Value '30'
        Invoke-Element $c 'ResetRotationButton'
        Wait-Element $c 'RotateAngleNumberBox' -Value '0'
        $null = Invoke-Ui $c click 'RotateAngleNumberBox'
        Send-Keys $c 'ctrl+a 30 tab'
        Wait-Element $c 'RotateAngleNumberBox' -Value '30'
        Invoke-Element $c 'CancelRotationButton'
        Wait-Element $c 'ApplyRotationButton' -Gone
        Wait-Element $c 'WorkspaceStatus' -Contains '320 x 240 px'
        Assert-Equal ([bool]::Parse((Get-UiProperty $c 'UndoShortcut' 'IsEnabled'))) $false 'Canceled rotation'

        Select-RailTool $c 'TransformToolsRail' 'PreciseRotateRailChoice' 'PreciseRotate' 'Precise rotation'
        $null = Invoke-Ui $c click 'RotateAngleNumberBox'
        Send-Keys $c 'ctrl+a 30 tab'
        Wait-Element $c 'RotateAngleNumberBox' -Value '30'
        Invoke-Element $c 'ApplyRotationButton'
        Wait-Element $c 'ApplyRotationButton' -Gone
        $null = Wait-Until 'both dimensions to expand after precise rotation' {
            $status = Get-UiProperty $c 'WorkspaceStatus' 'Name'
            $status -match '(\d+) x (\d+) px' -and [int]$Matches[1] -gt 320 -and [int]$Matches[2] -gt 240
        }
        Send-Keys $c 'ctrl+z'
        Wait-Element $c 'WorkspaceStatus' -Contains '320 x 240 px'
    } }

    @{ Suite = 'Geometry'; Name = 'measurements-guides-and-freehand-round-trip'; Run = {
        param($c)
        $process = Open-Png $c
        Send-Keys $c 'vk=0x41'
        Wait-Element $c 'ActiveToolTitle' -Contains 'Angle'
        # The drag runs from the first leg's end to the vertex; the click places the second leg's
        # end. Angles read clockwise from the first leg, so east then south is 90 degrees.
        Drag-Image $c 0.34 0.18 0.15 0.18
        Wait-Element $c 'MeasurementSummary' -Contains 'No measurements or guides'
        Click-Image $c 0.15 0.34
        Wait-Element $c 'MeasurementSummary' -Contains '1 measurement'
        Wait-Element $c 'AngleTextBlock' -Contains '90'

        Send-Keys $c 'vk=0x52'
        Wait-Element $c 'ActiveToolTitle' -Contains 'Rectangle'
        Drag-Image $c 0.45 0.18 0.69 0.34
        Wait-Element $c 'MeasurementSummary' -Contains '2 measurements'
        Select-RailTool $c 'ShapesRail' 'CircleRailChoice' 'Circle' 'Circle'
        Drag-Image $c 0.73 0.64 0.82 0.64
        Wait-Element $c 'MeasurementSummary' -Contains '3 measurements'

        Select-RailTool $c 'ShapesRail' 'PolygonRailChoice' 'Polygon' 'Polygon'
        Click-Image $c 0.19 0.53
        Click-Image $c 0.40 0.57
        Click-Image $c 0.32 0.73
        Click-Image $c 0.19 0.53
        Wait-Element $c 'MeasurementSummary' -Contains '4 measurements'
        Send-Keys $c 'ctrl+z'
        Wait-Element $c 'MeasurementSummary' -Contains '3 measurements'
        Send-Keys $c 'ctrl+y'
        Wait-Element $c 'MeasurementSummary' -Contains '4 measurements'

        Select-RailTool $c 'ShapesRail' 'FreehandRailChoice' 'MeasureInk' 'Freehand length'
        Drag-Image $c 0.83 0.22 0.83 0.45
        Wait-Element $c 'MeasurementSummary' -Contains '5 measurements'
        Select-RailTool $c 'ShapesRail' 'HorizontalGuideRailChoice' 'HorizontalGuide' 'Horizontal guide'
        Click-Image $c 0.42 0.86
        Wait-Element $c 'MeasurementSummary' -Contains '5 measurements, 1 guide'
        Select-RailTool $c 'ShapesRail' 'VerticalGuideRailChoice' 'VerticalGuide' 'Vertical guide'
        Click-Image $c 0.92 0.51
        Wait-Element $c 'MeasurementSummary' -Contains '5 measurements, 2 guides'

        $file = Save-EditorProject $c $process 'geometry.mcm'
        $saved = Read-McmMeasurements $file
        foreach ($kind in 'AngleMeasurements', 'RectangleMeasurements', 'CircleMeasurements',
            'PolygonMeasurements', 'InkStrokes', 'StrokeInfos', 'HorizontalLines', 'VerticalLines') {
            Assert-Equal $saved.$kind.Count 1 "Saved $kind"
        }
        $angle = $saved.AngleMeasurements[0]
        Assert-Near $angle.Point1Position.Y $angle.VertexPosition.Y 1 'First angle leg is horizontal'
        Assert-Near $angle.Point3Position.X $angle.VertexPosition.X 1 'Second angle leg is vertical'
        $rectangle = $saved.RectangleMeasurements[0]
        if ($rectangle.BottomRight.X -le $rectangle.TopLeft.X -or $rectangle.BottomRight.Y -le $rectangle.TopLeft.Y) {
            throw 'The rectangle did not preserve its dragged corners.'
        }
        $circle = $saved.CircleMeasurements[0]
        Assert-Near $circle.EdgePoint.Y $circle.Center.Y 1 'Horizontal radius'
        if ($circle.EdgePoint.X -le $circle.Center.X) { throw 'The circle did not preserve its radius.' }
        Assert-Equal $saved.PolygonMeasurements[0].Vertices.Count 3 'Saved polygon vertex count'
        if ($saved.StrokeInfos[0].PixelLength -le 0) { throw 'The freehand length was not recorded.' }

        Send-Keys $c 'ctrl+w'
        Wait-Element $c 'WorkspaceStatus' -Contains 'No document'
        Forward-File $c 'geometry.mcm'
        Wait-Element $c 'MeasurementSummary' -Contains '5 measurements, 2 guides'
        Wait-Element $c 'AngleTextBlock' -Contains '90'
        Wait-Element $c 'CircleTextBlock' -Contains 'pixels'
    } }

    @{ Suite = 'Geometry'; Name = 'construction-connects-shared-points-and-undoes-an-edge'; Run = {
        param($c)
        $process = Open-Png $c
        Select-RailTool $c 'ConstructionToolsRail' 'ConnectPointsRailChoice' 'ConstructionLine' 'Construction line'
        Click-Image $c 0.23 0.23
        Click-Image $c 0.49 0.23
        Click-Image $c 0.49 0.52
        $file = Save-EditorProject $c $process 'chain.mcm'
        $construction = (Read-McmMeasurements $file).Constructions
        Assert-Equal $construction.Count 1 'Saved construction count'
        Assert-Equal $construction[0].Points.Count 3 'Chain uses three points'
        Assert-Equal $construction[0].Lines.Count 2 'Chain contains two edges'
        $first = $construction[0].Lines[0]
        $second = $construction[0].Lines[1]
        $common = @(@($first.StartPointId, $first.EndPointId) | Where-Object { $_ -in $second.StartPointId, $second.EndPointId })
        Assert-Equal $common.Count 1 'The lines share one persisted point ID'
        Send-Keys $c 'ctrl+z'
        $undone = Save-EditorProject $c $process 'chain-undo.mcm'
        Assert-Equal (Read-McmMeasurements $undone).Constructions[0].Lines.Count 1 'Undo removes only the last edge'
    } }

    @{ Suite = 'Markup'; Name = 'pen-highlighter-arrow-erase-and-undo'; Run = {
        param($c)
        $process = Open-Png $c
        Add-Distance $c
        Send-Keys $c 'vk=0x50'
        Wait-Element $c 'ActiveToolTitle' -Contains 'Markup pen'
        Drag-Image $c 0.22 0.19 0.64 0.19
        Select-RailTool $c 'MarkupToolsRail' 'HighlighterRailChoice' 'MarkupHighlighter' 'Highlighter'
        Drag-Image $c 0.23 0.51 0.64 0.51
        Select-RailTool $c 'MarkupToolsRail' 'MarkupArrowRailChoice' 'MarkupArrow' 'Markup arrow'
        Drag-Image $c 0.24 0.71 0.61 0.79
        $file = Save-EditorProject $c $process 'markup-before-erase.mcm'
        $saved = Read-McmMeasurements $file
        Assert-Equal $saved.MarkupStrokes.Count 2 'Saved pen and highlighter strokes'
        Assert-Equal $saved.MarkupShapes.Count 1 'Saved arrow'
        $arrow = $saved.MarkupShapes[0]
        if ($arrow.Point2.X -le $arrow.Point1.X -or $arrow.Point2.Y -le $arrow.Point1.Y) {
            throw 'The arrow did not preserve both dragged endpoints.'
        }
        Assert-Equal $saved.MarkupStrokes[0].IsHighlighter $false 'Pen styling'
        Assert-Equal $saved.MarkupStrokes[1].IsHighlighter $true 'Highlighter styling'

        Select-RailTool $c 'MarkupToolsRail' 'EraserRailChoice' 'MarkupEraser' 'Markup eraser'
        Drag-Image $c 0.44 0.13 0.44 0.25
        $erased = Save-EditorProject $c $process 'markup-erased.mcm'
        $saved = Read-McmMeasurements $erased
        Assert-Equal $saved.MarkupStrokes.Count 1 'Erase by stroke leaves one stroke'
        Assert-Equal $saved.MarkupStrokes[0].IsHighlighter $true 'The highlighter survived erasing the pen'
        Assert-Equal $saved.MarkupShapes.Count 1 'The arrow survived erasing the pen'
        Assert-Equal $saved.DistanceMeasurements.Count 1 'Markup erasing does not affect measurements'

        Send-Keys $c 'ctrl+z'
        $restored = Save-EditorProject $c $process 'markup-undo.mcm'
        Assert-Equal (Read-McmMeasurements $restored).MarkupStrokes.Count 2 'Undo restores the erased stroke'
        Save-Screenshot $c 'markup-restored'
    } }

    @{ Suite = 'Legacy'; Name = 'legacy-opt-out-opens-v1-calibrated-project'; Run = {
        param($c)
        $file = Join-Path $c.Fixture 'calibration-v1.mcm'
        $sourceHash = (Get-FileHash -LiteralPath $file).Hash
        $process = Start-Target $c @('--legacy-workspace', $file)
        Set-TargetWindow $c $process
        Wait-Element $c 'DistanceTextBlock' -Contains 'mm'
        Wait-Element $c 'Markup V1'
        Wait-Element $c 'WorkspaceStatus' -Gone
        $null = Assert-Visible $c 'MainImage' 'Document image'
        Save-Screenshot $c 'legacy-project'
        Close-Workspace $c $process
        Assert-Equal (Get-FileHash -LiteralPath $file).Hash $sourceHash 'Legacy open preserves its source'
    } }
)
