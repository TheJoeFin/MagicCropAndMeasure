#requires -Version 7.0
param([string] $OutputDirectory = $PSScriptRoot)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$output = [IO.Directory]::CreateDirectory($OutputDirectory).FullName

function Write-FixturePackage([string] $name, [string] $metadata, [string] $measurements, [byte[]] $image) {
    $stream = [IO.File]::Create((Join-Path $output $name))
    try {
        $zip = [IO.Compression.ZipArchive]::new($stream, [IO.Compression.ZipArchiveMode]::Create, $true)
        try {
            $members = [ordered]@{
                'metadata.json' = [Text.Encoding]::UTF8.GetBytes(($metadata -replace '\r\n?', "`n") + "`n")
                'measurements.json' = [Text.Encoding]::UTF8.GetBytes(($measurements -replace '\r\n?', "`n") + "`n")
                'image.jpg' = $image
            }
            foreach ($member in $members.GetEnumerator()) {
                $entry = $zip.CreateEntry($member.Key, [IO.Compression.CompressionLevel]::NoCompression)
                $entry.LastWriteTime = [DateTimeOffset]::new(2000, 1, 1, 0, 0, 0, [TimeSpan]::Zero)
                $entryStream = $entry.Open()
                try {
                    $entryStream.Write($member.Value)
                }
                finally {
                    $entryStream.Dispose()
                }
            }
        }
        finally {
            $zip.Dispose()
        }
    }
    finally {
        $stream.Dispose()
    }
}

$sourcePath = Join-Path $output 'calibration-source.png'
$resizedPath = Join-Path $output 'calibration-resized.png'
$source = [Drawing.Bitmap]::new(320, 240, [Drawing.Imaging.PixelFormat]::Format24bppRgb)
$resized = [Drawing.Bitmap]::new(640, 360, [Drawing.Imaging.PixelFormat]::Format24bppRgb)
$legacyJpeg = [IO.MemoryStream]::new()
try {
    $chart = [Drawing.Graphics]::FromImage($source)
    try {
        $chart.Clear([Drawing.Color]::FromArgb(242, 242, 242))
        for ($x = 0; $x -lt $source.Width; $x += 20) {
            $chart.FillRectangle([Drawing.Brushes]::LightGray, $x, 0, 1, $source.Height)
        }
        for ($y = 0; $y -lt $source.Height; $y += 20) {
            $chart.FillRectangle([Drawing.Brushes]::LightGray, 0, $y, $source.Width, 1)
        }

        # A saved canvas position (x, y) corresponds to source position (x * 2/3, y).
        foreach ($point in @(@(40, 40), @(120, 40), @(200, 40), @(240, 120), @(40, 80), @(100, 120),
                             @(140, 110), @(180, 110), @(140, 190), @(220, 148), @(290, 201))) {
            $chart.FillRectangle([Drawing.Brushes]::SteelBlue, ($point[0] - 4), ($point[1] - 4), 9, 9)
        }
    }
    finally {
        $chart.Dispose()
    }

    $source.Save($sourcePath, [Drawing.Imaging.ImageFormat]::Png)
    $source.Save($legacyJpeg, [Drawing.Imaging.ImageFormat]::Jpeg)
    $resize = [Drawing.Graphics]::FromImage($resized)
    try {
        $resize.InterpolationMode = [Drawing.Drawing2D.InterpolationMode]::NearestNeighbor
        $resize.PixelOffsetMode = [Drawing.Drawing2D.PixelOffsetMode]::Half
        $resize.DrawImage($source, 0, 0, $resized.Width, $resized.Height)
    }
    finally {
        $resize.Dispose()
    }
    $resized.Save($resizedPath, [Drawing.Imaging.ImageFormat]::Png)

    $calibrationMetadata = @'
{
  "FormatVersion": 1,
  "CreationDate": "2000-01-01T00:00:00Z",
  "LastModified": "2000-01-01T00:00:00Z",
  "OriginalFilename": "calibration-source.png",
  "ProjectId": "10000000-0000-0000-0000-000000000001",
  "OriginalImageSize": { "Width": 320, "Height": 240 },
  "CurrentImageSize": { "Width": 497, "Height": 257 },
  "ImageStretch": 1
}
'@
    $calibrationMeasurements = @'
{
  "GlobalScaleFactor": 0.25,
  "GlobalUnits": "mm",
  "DistanceMeasurements": [
    { "Type": "Distance", "StartPosition": { "X": 60, "Y": 40 }, "EndPosition": { "X": 180, "Y": 40 }, "ScaleFactor": 0.25, "Units": "mm", "StrokeColor": "#FF0066FF" },
    { "Type": "Distance", "StartPosition": { "X": 300, "Y": 40 }, "EndPosition": { "X": 360, "Y": 120 }, "ScaleFactor": 0.25, "Units": "mm", "StrokeColor": "#FF0066FF" }
  ],
  "RectangleMeasurements": [
    { "Type": "Rectangle", "TopLeft": { "X": 60, "Y": 80 }, "BottomRight": { "X": 150, "Y": 120 }, "ScaleFactor": 0.25, "Units": "mm" }
  ],
  "Constructions": [
    {
      "Type": "Construction",
      "ScaleFactor": 0.25,
      "Units": "mm",
      "Points": [
        { "Id": "20000000-0000-0000-0000-000000000001", "Position": { "X": 210, "Y": 110 } },
        { "Id": "20000000-0000-0000-0000-000000000002", "Position": { "X": 270, "Y": 110 } },
        { "Id": "20000000-0000-0000-0000-000000000003", "Position": { "X": 210, "Y": 190 } }
      ],
      "Lines": [
        { "Id": "30000000-0000-0000-0000-000000000001", "StartPointId": "20000000-0000-0000-0000-000000000001", "EndPointId": "20000000-0000-0000-0000-000000000002", "ShowMeasurement": true },
        { "Id": "30000000-0000-0000-0000-000000000002", "StartPointId": "20000000-0000-0000-0000-000000000002", "EndPointId": "20000000-0000-0000-0000-000000000003" },
        { "Id": "30000000-0000-0000-0000-000000000003", "StartPointId": "20000000-0000-0000-0000-000000000003", "EndPointId": "20000000-0000-0000-0000-000000000001" }
      ]
    }
  ],
  "InkStrokes": [
    { "Points": [{ "X": 60, "Y": 170 }, { "X": 90, "Y": 210 }, { "X": 120, "Y": 210 }], "Color": { "A": 255, "R": 153, "G": 0, "B": 153 }, "Thickness": 4 }
  ],
  "StrokeInfos": [
    { "PixelLength": 80, "ScaledLength": 20, "Units": "mm", "DisplayPositionX": 126, "DisplayPositionY": 207 }
  ],
  "MarkupShapes": [
    { "Type": "MarkupShape", "ShapeType": 2, "Point1": { "X": 330, "Y": 148 }, "Point2": { "X": 435, "Y": 201 }, "StrokeColor": "#FFCE4400", "StrokeThickness": 3 }
  ],
  "MarkupTexts": [
    { "Type": "MarkupText", "Text": "Markup V1", "PositionX": 330, "PositionY": 126, "TextColor": "#FFCE4400", "FontSize": 16 }
  ],
  "MarkupStrokes": [
    { "Points": [{ "X": 331, "Y": 185 }, { "X": 378, "Y": 173 }, { "X": 432, "Y": 184 }], "Color": { "A": 255, "R": 255, "G": 210, "B": 0 }, "Thickness": 10, "IsHighlighter": true }
  ]
}
'@
    $legacyMetadata = @'
{
  "FormatVersion": 1,
  "CreationDate": "2000-01-01T00:00:00Z",
  "LastModified": "2000-01-01T00:00:00Z",
  "OriginalFilename": "calibration-source.jpg"
}
'@
    $legacyMeasurements = @'
{
  "DistanceMeasurements": [
    { "Type": "Distance", "StartPosition": { "X": 40, "Y": 40 }, "EndPosition": { "X": 120, "Y": 40 } }
  ]
}
'@

    Write-FixturePackage 'calibration-v1.mcm' $calibrationMetadata $calibrationMeasurements ([IO.File]::ReadAllBytes($resizedPath))
    Write-FixturePackage 'legacy-defaults.mcm' $legacyMetadata $legacyMeasurements ($legacyJpeg.ToArray())
}
finally {
    $legacyJpeg.Dispose()
    $resized.Dispose()
    $source.Dispose()
}
