# Quadrilateral Detection Feature

## Overview
This feature adds automatic quadrilateral detection using OpenCV to the Transform tool in MagickCrop. When activated, it analyzes the image to find rectangular shapes (like documents, papers, signs, etc.) and allows users to quickly select one for perspective correction, instead of manually positioning all four corner markers.

## How It Works

### Detection Algorithm
A single edge map with one set of thresholds misses a page as soon as one thing about the photo
is off: low contrast, a rounded or folded corner, a thumb over an edge, a corner cut off by the
frame. The detector therefore proposes candidates in many independent ways, then keeps only those
whose four sides lie on real edges in the photo, and ranks them. It errs towards offering more
shapes: choosing from a list is quicker than placing four corners by hand.

1. **Working copy**
   - The image is decoded in colour (grayscale files included) and reduced so its long side is
     at most 1024 pixels. Proposals are made on this copy.
   - Two planes are examined: brightness, and colour saturation when the photo has any colour,
     which separates a white page from a desk of the same brightness.

2. **Proposals** (each pass is independent, runs in parallel, and a failure costs only its own candidates)
   - Canny edges at three sensitivities, on a Gaussian- and a median-smoothed copy, closed with a
     small morphological close so a gap from a thumb or glare does not break the outline.
   - Otsu thresholds in both polarities (a light page on a dark desk and the reverse).
   - Adaptive (local mean) thresholds in both polarities, which follow a shadow across the page.
   - Each outline is reduced to its convex hull and then to four corners. A corner can be dropped,
     or two sides can be extended until they meet. That recovers the true corner of a rounded,
     folded or covered corner, and a corner outside the photo when the page runs off the frame.
     The four corners must fill at least 85% of the hull and the hull at least 85% of them.
   - A line pass finds straight edges with a probabilistic Hough transform, merges collinear
     pieces, and pairs roughly parallel lines into quadrilaterals. That finds a page whose outline
     never closes in any mask.

3. **Verification and ranking**
   - Every side is checked against the photo: samples along it must cross a consistent step in
     brightness (or saturation), with a threshold set from the photo's own texture so wood grain
     and print do not count. A side lying on the photo's border counts as half supported.
   - Candidates are dropped unless their sides average at least 45% support and the weakest side
     has at least 20%.
   - Near-identical candidates are merged; how many passes found a shape counts in its favour.
   - Confidence = 50% edge support (average and weakest side equally) + 20% size + 15% how close
     the corners are to right angles + 15% agreement between passes.

4. **Refinement**
   - Each side of the best candidates is refitted on the full-resolution image: edge positions are
     found to a fraction of a pixel along the side and a straight line is fitted through them,
     ignoring outliers. Corners are where those lines meet. A rounded corner therefore lands where
     its straight sides would meet, which is what perspective correction needs.
   - Corners may lie outside the image, by up to 12% of its short side, when the page runs off
     the frame.

5. **Results**
   - Up to `maxResults` distinct shapes, best first, corners labelled clockwise from the top-left.
   - Displayed in the selector; the first is placed automatically by the Transform tool.

### User Interface

#### New "Detect Shape" Button
- Located in the Transform tool panel
- Appears when Transform mode is activated
- Shows a progress indicator while processing

#### Selection Dialog
When quadrilaterals are detected, a dialog overlay appears showing:
- Preview thumbnail of each detected shape
- Confidence percentage
- Ability to select a shape with a click
- "Set Manually" option to fall back to manual positioning
- "Cancel" button to dismiss without changes

#### Automatic Corner Positioning
When a shape is selected:
- All four corner markers are automatically positioned
- The polyline connecting them is updated
- User can still manually adjust corners if needed
- Transform can be applied immediately or after adjustments

## Usage

### Basic Workflow
1. Open an image containing a rectangular object
2. Click "Edit" → "Perspective Correction" (or use the Transform tool)
3. Click the "Detect Shape" button
4. If shapes are found, a selection dialog appears
5. Click on the desired quadrilateral
6. Corners are automatically positioned
7. Adjust manually if needed
8. Apply the transform

### When to Use Manual Positioning
The auto-detection handles:
- ✅ Low contrast, and pages that differ from the desk only in colour
- ✅ Textured desks, shadows, mild blur and grayscale scans
- ✅ Rounded, folded or partly covered corners
- ✅ Pages that run off the edge of the photo
- ✅ Several shapes in one photo (each is offered)

Use manual positioning for:
- ❌ A page with no visible edge against its background
- ❌ Pages missing more than one side
- ❌ Shapes that are not four-sided, or sides that are strongly curved

## Technical Details

### Dependencies
- **Emgu.CV** v5.0.0.6584 - .NET wrapper for OpenCV
- **Emgu.CV.runtime.windows** v5.0.0.6584 - Native OpenCV binaries for Windows

### Key Classes

#### `QuadrilateralDetector`
Helper class in `MagickCrop.Helpers` namespace.

**Main Method:**
```csharp
public static DetectionResult DetectQuadrilateralsWithDimensions(
    string imagePath,
    double minArea = 0.05,   // fraction of the image area
    int maxResults = 5)
```
`DetectQuadrilaterals` overloads return the same list without (or through `out` parameters for)
the image dimensions. Corners are in image pixels and may lie slightly outside the image.

**Tuning constants** (private, at the top of the class):
- `WorkingLongSide = 1024` - size of the working copy that proposals are made on
- `EdgeWeight`, `SizeWeight`, `RectangularityWeight`, `AgreementWeight` (0.5 / 0.2 / 0.15 / 0.15) - confidence weights
- `MinMeanSideSupport = 0.45`, `MinSideSupport = 0.2` - how much of its sides must lie on edges for a shape to be offered
- `MinFill = 0.85` - how closely four corners must match the outline they came from
- `OffFrameFraction = 0.12` - how far outside the image a corner may be, as a fraction of the short side
- `DuplicateDiameterFraction = 0.02` - corners closer than this (of the short side) count as the same shape

#### `QuadrilateralSelector`
UserControl in `MagickCrop.Controls` namespace for displaying and selecting detected shapes.

**Events:**
- `QuadrilateralSelected` - Fired when user selects a shape
- `ManualSelection` - Fired when user chooses manual positioning
- `Cancelled` - Fired when user cancels the dialog

### Performance Considerations
- Detection runs asynchronously to keep UI responsive
- Progress indicator shown during processing
- Image loaded once and dimensions reused
- Typical processing time: about 0.2–0.4 s for a 2–6 megapixel photo, under 1 s for 12 megapixels

### Error Handling
- Gracefully handles missing or invalid images
- Shows user-friendly error messages
- Falls back to manual positioning on detection failure
- Specific exception handling for file and OpenCV errors

## Configuration

### Adjustable Parameters in Code
In `EditorSurface.xaml.cs`:
```csharp
private const double QuadDetectionMinArea = 0.01;  // 1% of image area
private const int QuadDetectionMaxResults = 10;    // Up to 10 candidates
```

The detector's own thresholds are listed under **Tuning constants** above. The edge, threshold
and line passes are set up in `Detect`; add a pass there rather than loosening the verification
thresholds, which are what keep texture and print out of the list.

## Testing

### Test Image
The repository includes `MagickCrop/Images/LetterPaperTest.jpg` (3264x1836 pixels) for testing the detection algorithm.

### Automated Tests
`MagickCrop.Tests/Helpers/QuadrilateralDetectorTests.cs` draws the cases the original single-pass
detector missed (rounded, folded and covered corners, low contrast, colour-only contrast,
grayscale, a page cut off by the frame, a page turned 40°, several cards at once) and checks the
right shape is ranked first with its corners within a few pixels. It also checks the sample photo.

`QuadDetectionBenchmark` compares the detector with a frozen copy of the original on 22 harder,
full-size scenes and writes overlays and a report. It is skipped unless `QUAD_BENCH_OUT` names an
output folder:
```powershell
$env:QUAD_BENCH_OUT = "$env:TEMP\quad-bench"
dotnet test .\MagickCrop.Tests\MagickCrop.Tests.csproj -c Release -p:Platform=x64 --filter "FullyQualifiedName~QuadDetectionBenchmark"
```

### Manual Testing Procedure
1. Build the application in Visual Studio
2. Run MagickCrop
3. Open the test image or any image with rectangular objects
4. Activate Transform mode
5. Click "Detect Shape"
6. Verify shapes are detected and can be selected
7. Verify corners are positioned correctly
8. Apply transform and verify result

### Expected Behavior
- Detection completes in < 1 second
- Top-ranked result matches the most prominent rectangle
- All four corners are accurately positioned
- Manual adjustment works after auto-positioning
- Transform produces correctly de-skewed image

## Security

### Vulnerability Scan
✅ No vulnerabilities found in dependencies (GitHub Advisory Database check)
✅ CodeQL security scan passed with 0 alerts

### Security Considerations
- File path validation prevents directory traversal
- Exception handling prevents information disclosure
- No unsafe code or external process execution
- Input validation on all user-provided data

## Future Enhancements

### Potential Improvements
1. **Adjustable Sensitivity** - UI controls for detection thresholds
2. **Preview Overlays** - Show all detected shapes on the image
3. **Smart Default Selection** - Auto-select most likely candidate
4. **Undo/Redo** - Revert to previous corner positions
5. **Saved Presets** - Remember detection settings per project
6. **Batch Processing** - Detect and correct multiple images
7. **ML-based Detection** - Use trained models for better accuracy

### User-Requested Features
- Ability to see all detected shapes highlighted on the image before selection
- Option to detect specific shapes (e.g., "only documents", "only signs")
- Integration with other measurement tools

## Troubleshooting

### No Shapes Detected
**Possible causes:**
- The page has no edge against its background in brightness or colour
- More than one side is hidden or out of the frame
- Rectangle is too small (< 1% of image area)

**Solutions:**
- Try adjusting the image (crop, increase contrast)
- Use manual positioning
- Adjust `QuadDetectionMinArea` constant in code

### Wrong Shape Selected
**Solutions:**
- Choose a different shape from the dialog
- Click "Set Manually" and position corners yourself
- Close other objects in the frame before capturing
- Ensure better lighting when taking the photograph

### Detection is Slow
**Possible causes:**
- Very large image (> 10 megapixels)
- Complex scene with many contours

**Solutions:**
- Resize image before processing
- Crop to area of interest
- Close other running applications

## Credits

### Libraries Used
- **OpenCV** - Computer vision algorithms
- **Emgu.CV** - .NET wrapper for OpenCV
- **ImageMagick** - Image processing and transformation
- **WPF-UI** - Modern UI controls

### References
- OpenCV documentation: https://docs.opencv.org/
- Emgu.CV documentation: http://www.emgu.com/wiki/
- Canny edge detection: https://en.wikipedia.org/wiki/Canny_edge_detector
- Contour detection: https://docs.opencv.org/4.x/d3/dc0/group__imgproc__shape.html
