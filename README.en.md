# LightView 光影

[简体中文](README.md) | **English**

LightView is an image viewer and annotation tool for Windows x64. Browse folders in separate tabs, scan photos in a masonry gallery, and mark up an image without leaving the viewer.

## Download V0.6.0 Preview

[Download the portable Windows x64 build](https://github.com/Barnett-JH/LightView/releases/download/v0.6.0-preview/LightView-0.6.0-win-x64.zip) · [Release notes, source code and SHA256 checksums](https://github.com/Barnett-JH/LightView/releases/tag/v0.6.0-preview)

Extract the entire ZIP to a writable folder and run `LightView.exe`. The portable build includes the .NET runtime. This preview is unsigned.

**Switch to English** on first launch by pressing `Ctrl + ,` to open Settings. Select **语言** (Language), choose **English** under **显示语言** (Display language), then click **应用** (Apply). The default language is Simplified Chinese. Some controls and the [user guide](使用说明.md) are in Chinese.

## Features

- **Viewing** — Preload nearby images, zoom with the mouse wheel, enter full screen, or use minimal mode and auto-hide the toolbars.
- **Browsing** — Open multiple tabs, switch between grid and masonry layouts, filter by filename, and bookmark folders.
- **Editing** — Draw rectangles, arrows, freehand strokes and numbered markers. Add text, pixelate an area, crop, flip, or export a PNG copy. Select an existing annotation to edit it again.
- **Appearance** — Choose light or dark mode, or follow the system setting. Click a theme card to preview it.

### Masonry gallery

![LightView showing generated sample images in a masonry layout](docs/screenshots/masonry.png)

### Quick editing

![LightView editor with arrows, labels and numbered markers on a sample image](docs/screenshots/editor.png)

## Build and test

Use PowerShell 7 and the .NET 11 SDK on Windows x64. The first build downloads dependencies from NuGet. Open `LightView.slnx` or run these commands from the repository root.

~~~powershell
./Build-LightView.ps1
./Build-LightView.ps1 -Smoke
./Build-LightView.ps1 -Benchmark
./Test-Performance.ps1 -AppFolder ./artifacts/Benchmark -Runs 3
~~~

The first command builds a portable app in `artifacts/LightView`, including the runtime, native DLLs, themes and language packs.

The second command builds and runs the smoke tests for viewing, editing, interface behavior and format support. The tests use 120 portrait and landscape images to exercise both gallery layouts, Chinese filename search, scrolling, favorites and repeated tab switching. Results and screenshots go to `artifacts/Smoke/smoke`.

The last two commands build and run the benchmarks. They use 32 synthetic 3840 × 2160 JPEGs to measure initial loading, memory usage after preloading, single-image navigation, sustained input and full-resolution rendering after key release. Results go to `artifacts/Benchmark/bench`. Close other LightView instances and keep system load comparable across runs.

The benchmarks also measure thread allocations when creating 10,000 file records, process memory with eight tabs, and average time from image selection to rendering. The file-record test uses synthetic paths and excludes image decoding.

For repeat builds, pass `-Destination` with a new empty directory. Use `-NoRestore` only if the same dependencies have already been restored. The `LIGHTVIEW_SMOKE` and `LIGHTVIEW_BENCH` symbols enable test code in their respective builds. When packaging a release, include the hidden `.lvportable` file and provide the corresponding source. Exclude personal settings, caches, logs and local test images.

## Maintenance

- `source/ImageGlass.Lib` contains the core logic and UI. The Windows launcher is in `source/ImageGlass.Win32`. Internal project names follow upstream conventions. The distributed executable is `LightView.exe`.
- In the library, `Windows/Main/MainWindow_View.axaml` and its code-behind handle the start page and image loading. Themes, icons and language packs live in `source/__assets/__app`.
- `Windows/Main/FolderWorkspace.cs` manages tabs, favorites and shortcuts. Inactive tabs retain paths and browsing state. `PhotoLibrary` finds visible items by column, reuses thumbnail controls and shares a cache with the filmstrip. Image decoding uses the same dependencies as version 0.4.
- `Windows/Main/ViewModes.cs` handles minimal mode, edge activation and toolbar visibility. The app creates `EditorSurface` on first use. Smoke tests check mode changes, canvas size, timed hiding and restoration. They also open static WebP, AVIF and JPEG XL samples generated with Magick.NET.
- `Windows/Main/QuickEditor.cs` handles quick editing. `MarkupDocument.cs` holds the current frame and working bitmap and replays edits for undo and redo. Tests cover crop and flip coordinates, erasing, pixelation, history branching, export and preservation of the original. They also generate `editor.png`.
- `Windows/Main/AnnotationSelection.cs` handles selection, dragging and selection outlines. `MarkGeometry.cs` calculates hit areas, handles and coordinates before and after cropping and flipping. Drag previews use a canvas buffer. Selection outlines stay out of copied and exported images.
- Set the release version in `source/Directory.Build.props`. The upstream configuration format has its own version. Portable mode uses `.lvportable` and `lightview.json`. Other installations store settings in the LightView folder under local application data. The instance name is `LIGHTVIEW_APP`.
- LightView ships without the upstream auto-updater and respects upstream library licenses and feature restrictions. The portable build uses the projects in `LightView.slnx`. The source archive contains the tagged code, assets and build scripts.

This preview was verified with .NET SDK 11.0.101.

## License

LightView is based on ImageGlass Classic and distributed under GPLv3. See [NOTICE.md](NOTICE.md) for attribution, the upstream version and the change history, and [LICENSE](LICENSE) for the full license.
