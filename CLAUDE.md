# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Project Overview

Magick Crop & Measure is a WPF desktop app (Windows 10+) that corrects perspective distortion in photos and provides measurement tools. It uses ImageMagick for image processing, Emgu.CV (OpenCV wrapper) for shape detection, and WPF-UI (Fluent Design) for the UI.

## Build Commands

```powershell
dotnet build .\MagickCrop\MagickCrop.csproj -c Release -p:Platform=x64
dotnet test .\MagickCrop.Tests\MagickCrop.Tests.csproj -c Release -p:Platform=x64
dotnet publish .\MagickCrop\MagickCrop.csproj -c Release -p:Platform=x64 -r win-x64 --self-contained -o .\bld\x64\MagickCrop-Self-Contained
```

Use `-p:Platform=ARM64` and `-r win-arm64` on Windows ARM64. The app and MSTest projects target .NET 10 for Windows. WPF component tests use `WpfTestDispatcher` and, where required, a hidden `HwndSource`; the v1 fixtures are copied beside the test output. Desktop and installed-build checks are separate: see [v2 desktop test plan](docs/v2/review-fixes-test-plan.md). The MSIX packaging project (`MagickCrop-Package\MagickCrop-Package.wapproj`) requires Visual Studio packaging tools.

## Architecture

### Key Namespaces

- `MagickCrop` — shared `EditorSurface.*` partials and the thin legacy `MainWindow` host
- `MagickCrop.Workspace` — `WorkspaceShell` hosts one editor per document; `WorkspaceDockHost` owns the AvalonDock bridge and pane-only layout
- `MagickCrop.ViewModels` — `MainWindowViewModel` (CommunityToolkit.Mvvm `ObservableObject`) + `IMainWindowView` interface
- `MagickCrop.Helpers` — stateless static helpers for image processing operations
- `MagickCrop.Controls` — WPF `UserControl` subclasses for measurement overlays and interactive controls
- `MagickCrop.Models` — DTOs, `UndoRedo` stack, `AspectRatio`, `DraggingMode` enum
- `MagickCrop.Models.MeasurementControls` — serializable DTOs for each measurement type
- `MagickCrop.Services` — `EditorDocumentSession` (snapshots, history and scratch lifetime), `WorkspaceDocuments` (path identity, Save As and close coordination), `WorkspaceStorage` (layout, recents and recovery), and the legacy `RecentProjectsManager`
- `MagickCrop.Behaviors` — `PinchZoomBehavior` attached property

### View / ViewModel Split

`EditorSurface` implements `IMainWindowView` and owns canvas tool state, gestures, and overlay rendering. Its WPF pointer handlers (`EditorSurface.Pointer.cs`) wrap each event and the live button and modifier state in a `CanvasPointerEvent` and forward it to internal `On*Pointer*` methods. Gesture tests call those directly. Take mouse capture through `CapturePointer`, not `CaptureMouse()`, and keep coordinate rules in `CanvasGestureMath`. `MainWindowViewModel` owns image commands and observable state. Both shells share the editor. The workspace routes actions to the active editor; the legacy tab controls adapt to the same editor methods.

The workspace is default. `--legacy-workspace` selects the legacy window and overrides `--workspace-preview`; `MAGICKCROP_WORKSPACE_PREVIEW=0` opts out unless `--workspace-preview` is supplied. Workspace launches forward existing file arguments and supported Share payloads to the running workspace for the same Windows user and session. Legacy launches do not forward.

### Image Processing Pipeline

Image mutations write to scratch files. The workspace uses lossless PNG for working edits and caps undo history at 100 snapshots per document. It retains files needed by snapshots, in-flight operations, or Reset to Original. Measurement-only history reuses the decoded image. The legacy shell still uses `UndoRedo` and `MagickImageUndoRedoItem`.

Key helpers:
- `QuadrilateralDetector` — Emgu.CV-based contour detection, returns `DetectedQuadrilateral` with confidence score
- `GridStraightenHelper` — polynomial distortion via ImageMagick for grid-based warp correction
- `UnWarpCorrector` — barrel/pincushion correction using transfinite interpolation + polynomial distortion
- `EdgeCorrectionHelper` — wavy-edge straightening using the same transfinite interpolation approach
- `ImageExtensions` / `MagickExtensions` — extension methods bridging WPF types and Magick.NET types

### Measurement Controls

Each measurement type (Distance, Angle, Rectangle, Polygon, Circle, VerticalLine, HorizontalLine) is a `UserControl` with a corresponding `*Dto` model for JSON serialization. Controls live on a WPF `Canvas` overlaid on the image.

### Project Persistence

`.mcm` files are ZIP archives with metadata, measurements and an `image.jpg` member. The workspace writes JPEG when saving an archive; the live image retains alpha until it is reopened from the archive. `WorkspaceStorage` keeps layout, thumbnail recents, and crash recovery under `%LocalAppData%\MagickCrop\Workspace`. Recovery copies are not explicit saves. Legacy `RecentProjectsManager` data stays under `%LocalAppData%\MagickCrop` and is not deleted by workspace recovery cleanup.

### UI Framework

Both hosts use WPF-UI `FluentWindow`. The workspace applies the system theme before showing the window and uses AvalonDock Arc Light/Dark or stock styling in High Contrast. The legacy host retains its dark startup theme.
