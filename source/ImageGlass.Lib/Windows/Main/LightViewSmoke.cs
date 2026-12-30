// LightView, 2026-12-29. GPL-3.0. Compiled only in local test builds.
#if LIGHTVIEW_SMOKE
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Input;
using Avalonia.Styling;
using ImageGlass.Common.ServiceProviders;
using ImageGlass.Common.Types;
using ImageGlass.Common.Photoing;
using ImageGlass.UI;
using SkiaSharp;

namespace ImageGlass.Common.Windows;

public partial class MainWindowView
{
    private async Task CheckAppearanceAsync(Action<bool, string> check, Action<string> capture)
    {
        var app = (App)Application.Current!;
        var osDark = Core.IsSystemDarkMode;
        var originalBackground = Core.Config.BackgroundColor;
        var vm = new SettingsViewModel();
        var view = new AppearanceSettingsView(vm, SettingsNavId.Appearance);
        for (var i = 0; i < 40 && view.PART_ThemeList.Children.Count < 2; i++) await Task.Delay(50);
        check(view.PART_ThemeList.Children.Count == 2, "appearance shows both built-in themes");

        var themeCards = view.PART_ThemeList.Children.OfType<Border>().ToArray();
        var cards = themeCards
            .Select(card => ((Grid)card.Child!).Children.OfType<StackPanel>().Last().Children.OfType<PhToolButton>().First())
            .ToArray();
        void ClickCard(int index) => cards[index].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        void SelectMode(AppearanceMode mode) => view.PART_AppearanceMode.SelectedItem =
            view.PART_AppearanceMode.Items.OfType<ComboBoxItem>().Single(item => Equals(item.Tag, mode));

        try
        {
            check(Core.Config.AppearanceMode == AppearanceMode.System, "existing profile defaults to follow system");
            Core.IsSystemDarkMode = true;
            await app.ApplyThemePackAsync();
            await Core.Config.SaveAsync();
            capture("theme-dark");
            var configPath = BHelper.ConfigDir(Config.CONFIG_USER);
            var beforePreview = File.ReadAllText(configPath);
            view.PART_SelectLightTheme.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            for(var i = 0; i < 20 && Core.Theme.Settings.IsDarkMode; i++) await Task.Delay(25);
            check(vm.GetValue(ConfigId.AppearanceMode, AppearanceMode.System) == AppearanceMode.Light
                && cards[1].IsChecked == true && !Core.Theme.Settings.IsDarkMode
                && app.RequestedThemeVariant == ThemeVariant.Light
                && view.PART_SelectLightTheme.IsChecked == true, "light overview button previews light immediately");
            check(view.PART_ThemePreviewHint.IsVisible && Core.Config.AppearanceMode == AppearanceMode.System
                && File.ReadAllText(configPath) == beforePreview, "preview keeps the stored appearance unchanged");
            check(app.PreviewBackgroundColor == Core.Theme.Colors.BgColor, "preview follows theme-managed background");
            await vm.DiscardAsync();
            check(Core.Config.AppearanceMode == AppearanceMode.System && Core.Theme.Settings.IsDarkMode,
                "cancel restores the previous theme");
            check(app.PreviewBackgroundColor == null && File.ReadAllText(configPath) == beforePreview,
                "cancel does not write preview to profile");

            SelectMode(AppearanceMode.System);
            using var pointer = new Avalonia.Input.Pointer(20, PointerType.Mouse, true);
            var lightCard = themeCards[1];
            var release = new PointerReleasedEventArgs(lightCard, pointer, lightCard, new Point(1, 1), 0,
                new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased),
                KeyModifiers.None, MouseButton.Left);
            var tap = new TappedEventArgs(InputElement.TappedEvent, release) { Source = lightCard };
            lightCard.RaiseEvent(tap);
            check(tap.Handled && vm.GetValue(ConfigId.AppearanceMode, AppearanceMode.System) == AppearanceMode.Light,
                "tapping the card background selects the theme");
            check(await vm.CommitAsync() && !Core.Theme.Settings.IsDarkMode
                && app.RequestedThemeVariant == ThemeVariant.Light, "apply switches to light without restarting");
            check(AddTab.ActualThemeVariant == ThemeVariant.Dark && LibraryButton.ActualThemeVariant == ThemeVariant.Dark,
                "workspace controls retain contrast against the dark workspace strip in light mode");
            await Task.Delay(300);
            capture("theme-light");
            check(File.ReadAllText(BHelper.ConfigDir(Config.CONFIG_USER)).Contains("\"AppearanceMode\": \"Light\""),
                "appearance mode saved to profile");
            check(BHelper.ColorFromHex(Core.Config.BackgroundColor) == BHelper.ColorFromHex(Core.Theme.Colors.BgColor),
                "theme background follows the chosen theme");

            Core.IsSystemDarkMode = false;
            Core.Config.BackgroundColor = "#365478FF";
            ClickCard(0);
            await app.ApplyThemePackAsync();
            check(Core.Theme.Settings.IsDarkMode && app.PreviewBackgroundColor == "#365478FF",
                "dark preview preserves a custom viewer background");
            check(await vm.CommitAsync() && Core.Theme.Settings.IsDarkMode
                && app.RequestedThemeVariant == ThemeVariant.Dark, "dark card applies on a light system");
            check(Core.Config.BackgroundColor == "#365478FF", "custom background survives theme changes");
            await app.ApplyThemePackAsync();
            check(Core.Theme.Settings.IsDarkMode, "explicit mode survives system theme refresh");
            SelectMode(AppearanceMode.System);
            await app.ApplyThemePackAsync();
            check(!Core.Theme.Settings.IsDarkMode && Core.Config.AppearanceMode == AppearanceMode.Dark,
                "mode selector previews system theme before applying");
            check(await vm.CommitAsync() && !Core.Theme.Settings.IsDarkMode, "follow system respects system light mode");

            vm.SetValue(ConfigId.AppearanceMode, AppearanceMode.Light);
            vm.SetValue(ConfigId.LightTheme, Const.DEFAULT_THEME);
            check(await vm.CommitAsync() && Core.Theme.FolderName == Const.DEFAULT_LIGHT_THEME,
                "explicit light mode falls back from a legacy dark pack assignment");
        }
        finally
        {
            await vm.DiscardAsync();
            Core.IsSystemDarkMode = osDark;
            Core.Config.BackgroundColor = originalBackground;
            vm.SetValue(ConfigId.AppearanceMode, AppearanceMode.System);
            vm.SetValue(ConfigId.LightTheme, Const.DEFAULT_LIGHT_THEME);
            vm.SetValue(ConfigId.DarkTheme, Const.DEFAULT_THEME);
            await vm.CommitAsync();
        }
    }

    private async Task RunSmokeAsync()
    {
        var root = Path.Combine(AppContext.BaseDirectory,"smoke");
        var log = Path.Combine(root, "test.log");
        if (!Directory.Exists(root)) return;
        void Check(bool ok,string what)
        {
            File.AppendAllText(log, (ok ? "PASS " : "FAIL ") + what + "\n");
            if(!ok) throw new Exception(what);
        }
        void Capture(string name)
        {
            var v = App.MainWindow;
            using var bmp = new RenderTargetBitmap(new PixelSize((int)v.Bounds.Width,(int)v.Bounds.Height));
            bmp.Render(v);
            using var output = File.Create(Path.Combine(root,name+".png"));
            bmp.Save(output, new PngBitmapEncoderOptions());
        }
        void Escape()
        {
            var key = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape };
            App.MainWindow.RaiseEvent(key);
            App.MainWindow.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyUpEvent, Key = Key.Escape });
            Check(key.Handled && App.MainWindow.IsVisible, "Escape stays in the main window");
        }
        async Task Loaded(string file)
        {
            for(int i=0;i<150;i++)
            {
                if (PART_Viewer.Photo is { State: PhotoState.Loaded, Error: null } p &&
                    Path.GetFileName(p.FilePath)==file && p.Width>0 && p.Height>0) break;
                await Task.Delay(80);
            }
            await Task.Delay(220);
            var current=PART_Viewer.Photo;
            Check(current?.State==PhotoState.Loaded && current.Error==null &&
                Path.GetFileName(current.FilePath)==file && current.Width>0 && current.Height>0,
                $"{file} {current?.Width}x{current?.Height} {current?.State} {current?.Error}");
        }
        try
        {
            await Task.Delay(950);
            File.WriteAllText(log,"LightView "+Core.BuildInfo.FullVersion+"\n");
            Capture("start");
            Check(PART_Start.IsVisible && !PART_Gallery.IsVisible && PART_Viewer.Photo==null, "start page");
            Escape();
            Check(Core.Config.Language.Contains("Chinese Simplified"), Core.Config.Language);
            Check(ConfigMode.IsPortable && BHelper.AppName=="LightView", "independent portable profile");
            Check(new[] { "LICENSE", "NOTICE.md", "使用说明.md", "RELEASE-NOTES.md" }
                .All(name => File.Exists(Path.Combine(AppContext.BaseDirectory, name))),
                "portable build includes local help, release notes and license notices");
            await CheckAppearanceAsync(Check, Capture);
            Check(FeatureManager.IsLocked(API.IG_CheckForUpdate) && Core.Config.AutoUpdate=="0", "no upstream updates");
            Check(Core.Config.CacheMaxFiles==4 && Core.Config.CacheMaxMemoryInMb==128,"cache defaults");
            var cases = 0;
            for (int count = 1; count <= 64; ++count)
            for (int center=0; center<count; ++center)
            for (int flags=0; flags<8; ++flags)
            {
                bool back=(flags&1)!=0, slide=(flags&2)!=0, loop=(flags&4)!=0;
                var sequence=PhotoManager.Neighbors(center,count,back,slide,loop).ToArray();
                if (sequence.Length != (slide && !loop ? count-center-1 : count-1)
                    || sequence.Distinct().Count()!=sequence.Length
                    || sequence.Any(i=>i<0 || i>=count || i==center)
                    || (slide && !loop && sequence.Any(i=>i<=center)))
                    throw new Exception($"Bad cache order {count}/{center}/{flags}");
                cases++;
            }
            Check(cases==16640,"16640 cache ordering cases");
            Check(PhotoManager.Neighbors(50,10000000,true,false,true).Take(4).SequenceEqual(new[]{49,48,51,47}),"lazy reverse prefetch");
            var folder=Path.Combine(root,"图片 samples");
            var files=Directory.GetFiles(folder).Select(s=>Path.GetFileName(s)).OrderBy(s=>s).ToArray();
            await Core.API.RunApiAsync(API.IG_OpenPath,folder);
            await Loaded(files[0]);
            Check(!PART_Start.IsVisible && PART_Gallery.IsVisible && Core.Photos.Count==files.Length,"folder list and start page transition");
            Capture("viewer");
            Check(_editor == null, "deferred editor controls");
            foreach (var ext in new[] { "jpg", "tiff", "avif", "heic", "webp", "cr3", "nef", "jxl" })
                File.AppendAllText(log, $"Magick {ext} read={MagickCodec.CanRead("probe."+ext)} write={MagickCodec.CanWrite("probe."+ext)}\n");
            HandleViewShortcut(new KeyEventArgs { Key = Key.Z, KeyModifiers = KeyModifiers.Alt });
            await Task.Delay(230);
            Check(_minimalActive && App.MainWindow.IsFrameless && !PART_Gallery.IsVisible &&
                !PART_EditStrip.IsVisible && !PART_Toolbar.IsVisible, "minimal mode, no bars or filmstrip");
            Capture("minimal");
            var canvas = PART_Viewer.Bounds;
            RevealEdge(2);
            await Task.Delay(120);
            Check(WorkspaceBar.IsVisible && PART_Toolbar.IsVisible && !PART_EditStrip.IsVisible && canvas == PART_Viewer.Bounds, "top edge preserves viewport");
            Capture("edge-top");
            RevealEdge(Bounds.Height-2);
            await Task.Delay(120);
            Check(PART_EditStrip.IsVisible && !PART_Toolbar.IsVisible && canvas == PART_Viewer.Bounds, "bottom edge preserves viewport");
            Capture("edge");
            Check(SelectTool(MarkTool.Pen) && PART_EditStrip.IsVisible && !_floatingBars, "editor pins tools in minimal mode");
            ExitEditor(discard: true);
            Check(_minimalActive && !PART_EditStrip.IsVisible, "back to minimal view");
            Escape();
            Check(_minimalActive, "idle Escape preserves minimal mode");
            HandleViewShortcut(new KeyEventArgs { Key = Key.Z, KeyModifiers = KeyModifiers.Alt });
            await Task.Delay(180);
            Check(!_minimalActive && PART_Gallery.IsVisible && PART_Toolbar.IsVisible && PART_EditStrip.IsVisible,
                "Alt+Z restores layout");
            HandleViewShortcut(new KeyEventArgs { Key = Key.H, KeyModifiers = KeyModifiers.Alt | KeyModifiers.Control });
            await Task.Delay(100);
            Check(!PART_Toolbar.IsVisible && PART_Gallery.IsVisible && !PART_EditStrip.IsVisible, "auto hide preserves filmstrip");
            RevealEdge(0);
            RevealEdge(Bounds.Height / 2);
            await Task.Delay(1600);
            Check(!PART_Toolbar.IsVisible, "auto hide timer");
            Core.Config.AutoHideBars = false;
            await Task.Delay(120);
            Check(!App.MainWindow.IsFrameless && !Core.Config.AutoHideBars && !Core.Config.MinimalView &&
                Avalonia.Controls.Grid.GetRowSpan(PART_Toolbar) == 1, "window frame and toolbar row restored");
            Check(PART_EditStrip.IsVisible && _tools.Count == 12 && _swatches.Count == 9 && _document == null,
                "inline tool strip without an editing raster");
            void ClickTool(MarkTool tool) =>
                _tools[tool].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            ClickTool(MarkTool.Rectangle);
            Check(IsEditing && PART_EditLayer.IsVisible, "start quick editor from button");
            await Task.Delay(260);
            var doc = _document!;
            var fit = EditImageRect();
            Check(MapPoint(fit.Center) == new SKPoint(800, 450), "canvas coordinates");
            var source = doc.Pixels.GetPixel(100, 100);
            void Draw(MarkTool tool, int x, int y, int u, int v) =>
                CommitMark(new Mark(tool, [new(x, y), new(u, v)], _ink, _thickness));
            using var pointer = new Avalonia.Input.Pointer(197, PointerType.Mouse, true);
            Point At(int x, int y) => _editor.EditCanvas.TranslatePoint(
                new Point(fit.X + x * fit.Width / 1600, fit.Y + y * fit.Height / 900), App.MainWindow)!.Value;
            var down = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
            var up = new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonReleased);
            Point WindowPoint(Point at) => _editor.EditCanvas.TranslatePoint(at, App.MainWindow)!.Value;
            void Wheel(Point at, double steps)
            {
                var evt = new PointerWheelEventArgs(_editor.EditCanvas, pointer, App.MainWindow,
                    WindowPoint(at), 10, up, KeyModifiers.None, new Vector(0, steps));
                _editor.EditCanvas.RaiseEvent(evt);
                Check(evt.Handled, "editor consumed wheel");
            }
            void Space(bool held)
            {
                var evt = new KeyEventArgs { RoutedEvent = held ? InputElement.KeyDownEvent : InputElement.KeyUpEvent, Key = Key.Space };
                _editor.EditCanvas.RaiseEvent(evt);
                Check(evt.Handled && _spaceHeld == held, held ? "Space enables pan" : "Space release restores tool");
            }
            void Press(Point at) => _editor.EditCanvas.RaiseEvent(new PointerPressedEventArgs(
                _editor.EditCanvas, pointer, App.MainWindow, WindowPoint(at), 11, down, KeyModifiers.None, 1));
            void Move(Point at) => _editor.EditCanvas.RaiseEvent(new PointerEventArgs(
                InputElement.PointerMovedEvent, _editor.EditCanvas, pointer, App.MainWindow, WindowPoint(at), 12, down, KeyModifiers.None));
            void Release(Point at) => _editor.EditCanvas.RaiseEvent(new PointerReleasedEventArgs(
                _editor.EditCanvas, pointer, App.MainWindow, WindowPoint(at), 13, up, KeyModifiers.None, MouseButton.Left));
            Point ImagePoint(float x, float y)
            {
                var image = EditImageRect();
                return new(image.X + x * image.Width / doc.Pixels.Width, image.Y + y * image.Height / doc.Pixels.Height);
            }
            void Pick(float x, float y)
            {
                var p = ImagePoint(x, y);
                Press(p);
                Release(p);
            }
            void Drag(float x, float y, float x2, float y2)
            {
                Press(ImagePoint(x,y));
                var end = ImagePoint(x2,y2);
                Move(end);
                Release(end);
            }
            void DeleteMark()
            {
                var key = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Delete };
                _editor.EditCanvas.RaiseEvent(key);
                Check(key.Handled && SelectedMark == null && IsEditing, "Delete removes only the selected annotation");
            }
            _editor!.EditCanvas.RaiseEvent(new PointerPressedEventArgs(_editor.EditCanvas, pointer, App.MainWindow, At(100,100), 1, down, KeyModifiers.None, 1));
            _editor.EditCanvas.RaiseEvent(new PointerEventArgs(InputElement.PointerMovedEvent, _editor.EditCanvas, pointer,
                App.MainWindow, At(450,270), 2, down, KeyModifiers.None));
            await Task.Delay(60);
            Check(_stroke.Count == 2 && !doc.Dirty, "mouse drag preview without changing pixels");
            Escape();
            Check(IsEditing && _tool == MarkTool.Rectangle && _stroke.Count == 0 && _pointer == null && !doc.Dirty, "Escape cancels uncommitted stroke first");
            _editor.EditCanvas.RaiseEvent(new PointerPressedEventArgs(_editor.EditCanvas, pointer, App.MainWindow, At(100,100), 2, down, KeyModifiers.None, 1));
            _editor.EditCanvas.RaiseEvent(new PointerReleasedEventArgs(_editor.EditCanvas, pointer, App.MainWindow, At(480,290), 3, up, KeyModifiers.None, MouseButton.Left));
            Check(doc.Pixels.GetPixel(100, 100) == _ink && !ExitEditor() && _editor.EditConfirm.IsVisible, "rectangle and guard against losing edits");
            Escape();
            Check(!_editor.EditConfirm.IsVisible && doc.Dirty, "Escape dismisses confirmation without losing edits");
            EditorKeyDown(new KeyEventArgs { Key = Key.Z, KeyModifiers = KeyModifiers.Control });
            Check(!doc.Dirty && doc.Pixels.GetPixel(100, 100) == source, "undo pixels");
            EditorKeyDown(new KeyEventArgs { Key = Key.Y, KeyModifiers = KeyModifiers.Control });
            Check(doc.Pixels.GetPixel(100, 100) == _ink, "redo pixels");
            var originalInk = _ink;
            Pick(300, 100);
            Check(SelectedMark?.Tool == MarkTool.Rectangle && !doc.CanRedo, "click drawn rectangle with drawing tool active");
            Drag(300,100,410,180);
            Check(doc.Pixels.GetPixel(210,180) == originalInk && doc.Pixels.GetPixel(100,100) == source, "move restores previous pixels");
            Drag(590,370,780,440);
            Check(doc.Pixels.GetPixel(780,440) == originalInk && doc.Pixels.GetPixel(210,180) == originalInk, "corner resize keeps opposite corner");
            var green = SKColor.Parse("22B96A");
            ((Avalonia.Controls.Button)_swatches[green].Parent!).RaiseEvent(
                new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
            Check(doc.Pixels.GetPixel(780,440) == green && _ink == originalInk, "change selected color independently");
            await Task.Delay(130);
            Capture("selected");
            Press(ImagePoint(470,180));
            Move(ImagePoint(480,290));
            Escape();
            Release(ImagePoint(480,290));
            Check(SelectedMark == null && doc.Pixels.GetPixel(780,440) == green, "Escape cancels a selection drag without editing");
            Pick(400,270);
            Check(SelectedMark?.Tool == MarkTool.Rectangle, "pick inside a rectangle in hand mode");
            DeleteMark();
            Check(doc.Pixels.GetPixel(210,180) != green, "deleted pixels restored");
            History(false);
            Check(doc.Pixels.GetPixel(210,180) == green, "undo deletion");
            History(true);
            Check(doc.Pixels.GetPixel(210,180) != green, "redo deletion");
            for (int i = 0; i < 4; i++) History(false);
            Check(doc.Pixels.GetPixel(100,100) == originalInk, "undo color, resize and move independently");
            Draw(MarkTool.Crop, 660, 530, 60, 30);
            Check(doc.Pixels.Width == 600 && doc.Pixels.Height == 500 && doc.Pixels.GetPixel(40,70) == _ink, "reverse crop");
            var cropped = EditImageRect();
            var label = _editor.EditZoom.Text;
            Draw(MarkTool.Crop, 0, 0, 300, 250);
            Check(EditImageRect().Width == cropped.Width && _editor.EditZoom.Text != label,
                "equal-aspect crop updates displayed zoom");
            History(false);
            Wheel(cropped.Center, 1);
            var zoomedCrop = EditImageRect();
            Check(zoomedCrop.Width > cropped.Width, "wheel works after crop");
            History(false);
            Check(EditImageRect() == fit, "undo crop restores previous framing");
            History(true);
            Check(EditImageRect() == zoomedCrop, "redo crop restores cropped framing");
            SelectTool(MarkTool.FlipX);
            Check(doc.Pixels.GetPixel(559,70) == _ink, "horizontal flip");
            SelectTool(MarkTool.FlipY);
            Check(doc.Pixels.GetPixel(559,429) == _ink, "vertical flip");
            Pick(400,430);
            Check(SelectedMark?.Tool == MarkTool.Rectangle, "pick after crop and two flips");
            Drag(400,430,390,390);
            Check(doc.Pixels.GetPixel(549,389) == originalInk, "move in flipped coordinates");
            History(false);
            Draw(MarkTool.Eraser, 540, 429, 580, 429);
            Check(doc.Pixels.GetPixel(559,429) == source, "eraser follows crop and both flips");
            var file = Path.Combine(root, "编辑副本-" + Guid.NewGuid().ToString("N") + ".png");
            doc.Export(file);
            using (var png = SKBitmap.Decode(file))
                Check(!doc.Dirty && png.Width == 600 && png.GetPixel(559,429) == source, "PNG roundtrip");
            try { doc.Export(doc.FileName); throw new Exception("overwrote original"); }
            catch (IOException) { Check(true, "reject original"); }
            while (doc.CanUndo) History(false);
            Draw(MarkTool.Mosaic, 60, 60, 350, 380);
            Check(doc.Pixels.GetPixel(61,61) == doc.Pixels.GetPixel(61,72) &&
                doc.Pixels.GetPixel(61,61) != doc.Pixels.GetPixel(61,112), "mosaic blocks");
            Draw(MarkTool.Line, 100, 100, 320, 100);
            Draw(MarkTool.Pen, 320, 100, 100, 390);
            Check(doc.Pixels.GetPixel(220,100) == _ink && doc.Pixels.GetPixel(210,245) == _ink, "line and pen");
            Pick(210,245);
            Check(SelectedMark?.Tool == MarkTool.Pen, "pen segment hit");
            SetInk(green);
            Check(doc.Pixels.GetPixel(210,245) == green && doc.Pixels.GetPixel(220,100) == _ink,
                "pen recolor leaves earlier line unchanged");
            Pick(210,100);
            Check(SelectedMark?.Tool == MarkTool.Line, "click switches selection to a line");
            Drag(100,100,80,180);
            Check(SelectedMark!.Points[0] == new SKPoint(80,180), "line start moves independently");
            DeleteMark();
            Check(doc.Pixels.GetPixel(210,245) == green, "deleting line preserves pen");
            while (doc.CanUndo) History(false);
            SetInk(SKColors.White);
            Draw(MarkTool.Ellipse, 923, 119, 1253, 449);
            Draw(MarkTool.Arrow, 775, 212, 891, 252);
            Draw(MarkTool.Number, 493, 201, 493, 201);
            Check(doc.NextNumber == 2, "auto numbering");
            SelectTool(MarkTool.Text);
            _anchor = new SKPoint(548, 201);
            _editor.EditText.Text = "落日余晖";
            FinishText();
            SetInk(SKColor.Parse("FFCC28"));
            Draw(MarkTool.Number, 493, 575, 493, 575);
            _anchor = new SKPoint(548, 575);
            _editor.EditText.Text = "远山层次";
            FinishText();
            Draw(MarkTool.Arrow, 430, 569, 290, 462);
            SelectTool(MarkTool.Arrow);
            await Task.Delay(240);
            Capture("editor");
            Check(doc.NextNumber == 3 && !doc.CanRedo && doc.Dirty, "numbering and branched history");
            Pick(1088,119);
            Check(SelectedMark?.Tool == MarkTool.Ellipse, "ellipse edge selection");
            Pick(100,700);
            Check(SelectedMark == null && IsEditing, "empty canvas click clears selection");
            Pick(830,232);
            Check(SelectedMark?.Tool == MarkTool.Arrow, "arrow shaft hit");
            Drag(891,252,920,330);
            Check(SelectedMark!.Points[^1] == new SKPoint(920,330), "resize arrow by its endpoint");
            Escape();
            Pick(608,201);
            Check(SelectedMark?.Text == "落日余晖", "text hit within glyph bounds");
            var textBounds = MarkGeometry.Box(SelectedMark!);
            var oldWidth = SelectedMark!.Width;
            Drag(textBounds.Right, textBounds.Bottom, textBounds.Right + 135, textBounds.Bottom + 36);
            Check(SelectedMark!.Width > oldWidth, "resize text proportionally");
            Drag(610,204,572,332);
            SetInk(green);
            Check(SelectedMark!.Color == green && SelectedMark.Points[0].Y > 300, "move and recolor text");
            await Task.Delay(130);
            Capture("text-selected");
            DeleteMark();
            History(false);
            Pick(493,201);
            Check(SelectedMark?.Number == 1, "number badge hit");
            DeleteMark();
            Pick(493,575);
            Check(SelectedMark?.Number == 2 && doc.NextNumber == 3, "deleting a badge preserves other numbers");
            var selectionExport = Path.Combine(root, $"selected-{Guid.NewGuid():N}.png");
            doc.Export(selectionExport);
            using (var flat = SKBitmap.Decode(selectionExport))
            {
                var handle = MarkGeometry.Handles(SelectedMark!, HandlePadding)[0];
                Check(flat.GetPixel((int)handle.X,(int)handle.Y) == doc.Pixels.GetPixel((int)handle.X,(int)handle.Y) &&
                    flat.GetPixel(493,575) == doc.Pixels.GetPixel(493,575) && !doc.Dirty, "export excludes selection handles");
            }
            SetInk(green);
            History(false);
            Check(!doc.Dirty, "undo revision restores saved state");
            ExitEditor(discard: true);
            Check(_document == null && _preview == null && PART_Layout.IsEnabled, "release editor resources");
            await Core.API.RunApiAsync(API.IG_SetZoom,"1");
            await Task.Delay(350);
            Check(Math.Abs(PART_Viewer.ZoomFactor-1)<0.01, "actual size");
            await Core.API.RunApiAsync(API.IG_ZoomIn);
            await Task.Delay(350);
            Check(PART_Viewer.ZoomFactor>1,"zoom in");
            foreach (double zoom in new[] { 2.0, .15 })
            {
                PART_Viewer.SetZoomFactor(zoom, true);
                if (zoom > 1) PART_Viewer.PanTo(111, 57, null);
                await Task.Delay(250);
                var src = PART_Viewer.SrcRect;
                var dst = PART_Viewer.DestRect;
                var probe = PART_Viewer.TranslatePoint(dst.Center, this)!.Value;
                Escape();
                Check(PART_Viewer.SrcRect == src && PART_Viewer.DestRect == dst, "idle Escape leaves image unchanged");
                if (zoom > 1) Capture("zoom-before");
                ClickTool(MarkTool.Rectangle);
                await Task.Delay(240);
                if (zoom > 1) Capture("zoom-edit");
                Check(_paintedImage == EditImageRect() && _paintedViewport == _editor.EditCanvas.Bounds.Size &&
                    _editor.EditPreview.Bounds.Size == _paintedViewport, $"first painted {zoom}x preview matches final layout");
                foreach (var tool in new[] { MarkTool.Rectangle, MarkTool.Arrow, MarkTool.Mosaic, MarkTool.Crop, MarkTool.Text })
                {
                    if (tool != MarkTool.Rectangle) ClickTool(tool);
                    var editorPoint = this.TranslatePoint(probe, _editor.EditCanvas)!.Value;
                    var mapped = MapPoint(editorPoint);
                    var image = EditImageRect();
                    Check(_tool == tool && Math.Abs(mapped.X - src.Center.X) < .01 && Math.Abs(mapped.Y - src.Center.Y) < .01 &&
                        Math.Abs(image.Width * src.Width / _document!.Pixels.Width - dst.Width) < .01 &&
                        _preview!.PixelSize.Width <= 2048 && _preview.PixelSize.Height <= 2048, $"preserve {zoom}x zoom and pan for {tool}");
                }
                _editor.EditTextPanel.IsVisible = true;
                _editor.EditText.Text = "取消输入";
                _editor.EditText.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Space });
                Check(!_spaceHeld, "Space remains available for typing");
                Escape();
                Check(IsEditing && _tool == MarkTool.Text && !_editor.EditTextPanel.IsVisible && !_document!.Dirty, "Escape cancels text only");
                await Task.Delay(100);
                var start = EditImageRect();
                var pt = this.TranslatePoint(probe, _editor.EditCanvas)!.Value + new Vector(23, 11);
                var px = MapPoint(pt);
                Wheel(pt, 1);
                Check(EditImageRect().Width > start.Width && MapPoint(pt) == px, "wheel in keeps cursor pixel fixed");
                Wheel(pt, -1);
                Check(Math.Abs(EditImageRect().Width - start.Width) < .01 && MapPoint(pt) == px, "wheel out reverses zoom");
                Wheel(pt, 1);
                var enlarged = EditImageRect();
                var offset = new Vector(-43, 24);
                Space(true);
                Press(pt);
                Move(pt + offset);
                Check(MapPoint(pt + offset) == px && _panPointer == pointer && _stroke.Count == 0, "drag follows pointer without drawing");
                Escape();
                Release(pt + offset);
                Check(_panPointer == null && EditImageRect() == enlarged && IsEditing, "Escape reverts active pan");
                Press(pt);
                Move(pt + offset);
                if (zoom > 1) Space(false);
                Release(pt + offset);
                if (zoom < 1) Space(false);
                await Task.Delay(100);
                Check(_panPointer == null && MapPoint(pt + offset) == px && !_document!.CanUndo &&
                    !_editor.EditTextPanel.IsVisible && _tool == MarkTool.Text && _paintedImage == EditImageRect(),
                    $"pan release at {zoom}x retains tool and adds no history");
                if (zoom > 1) Capture("pan");
                SelectTool(MarkTool.Number);
                Press(pt + offset);
                Release(pt + offset);
                Check(_document!.CanUndo && _document.NextNumber == 2 && _anchor == px, "annotation maps to original pixel after zoom and drag");
                History(false);
                Check(!_document.Dirty && MapPoint(pt + offset) == px, "undo affects annotation only");
                ClickTool(MarkTool.Rectangle);
                var from = pt + offset;
                Press(from);
                Release(from + new Vector(48, 35));
                Check(_document.Dirty && _tools[MarkTool.Rectangle].Classes.Contains("active"), "draw rectangle before toggling");
                var beforePan = EditImageRect();
                Escape();
                Escape();
                Check(IsEditing && _tool == null && _tools.Values.All(b => !b.Classes.Contains("active")) &&
                    !_editor.EditConfirm.IsVisible && _document.Dirty && _editor.EditCanvas.Cursor == _handCursor &&
                    EditImageRect() == beforePan, "repeated Escape keeps unsaved rectangle and framing in hand mode");
                Press(from);
                Move(pt);
                Release(pt);
                await Task.Delay(100);
                Check(!_spaceHeld && _panPointer == null && _stroke.Count == 0 && _document.Dirty &&
                    MapPoint(pt) == px && _paintedImage == EditImageRect(), $"direct left drag moves annotated image at {zoom}x");
                if (zoom > 1) Capture("hand");
                Press(pt);
                Move(from);
                Escape();
                Release(from);
                Check(IsEditing && _tool == null && MapPoint(pt) == px, "Escape reverts direct drag and stays in hand mode");
                Press(pt);
                Release(pt);
                Check(SelectedMark?.Tool == MarkTool.Rectangle && MapPoint(pt) == px, $"select after zoom and pan at {zoom}x");
                Escape();
                History(false);
                Check(!_document.CanUndo && !_document.Dirty && MapPoint(pt) == px, "direct pan creates no undo item");
                foreach (var kind in _tools.Keys.Where(k => k is not (MarkTool.FlipX or MarkTool.FlipY)))
                {
                    ClickTool(kind);
                    bool selected = _tool == kind && _tools[kind].Classes.Contains("active") && _editor.EditCanvas.Cursor == _markCursor;
                    ClickTool(kind);
                    Check(selected && _tool == null && _editor.EditCanvas.Cursor == _handCursor && !_document.Dirty,
                        $"toggle {kind} back to direct drag");
                    ClickTool(kind);
                    Escape();
                    Check(IsEditing && _tool == null && !_tools[kind].Classes.Contains("active") &&
                        _editor.EditCanvas.Cursor == _handCursor && !_document.Dirty && MapPoint(pt) == px,
                        $"Escape deselects {kind} and preserves editor position");
                }
                Escape();
                Check(IsEditing && _tool == null && !_editor.EditConfirm.IsVisible, "idle Escape stays in editor");
                _editor.EditBack.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                await Task.Delay(240);
                Check(!IsEditing && Math.Abs(PART_Viewer.ZoomFactor - zoom) < .001 &&
                    Math.Abs(PART_Viewer.SrcRect.X - src.X) < .01 && Math.Abs(PART_Viewer.SrcRect.Y - src.Y) < .01,
                    $"return from {zoom}x editing preserves viewport");
            }
            PART_Viewer.SetZoomMode();
            for(int i=1;i<files.Length;i++)
            {
                await Core.API.RunApiAsync(API.IG_ViewNext);
                await Loaded(files[i]);
            }
            await Core.API.RunApiAsync(API.IG_ViewPrevious);
            await Loaded(files[^2]);
            await Core.API.RunApiAsync(API.IG_ToggleGallery);
            await Task.Delay(260);
            Check(!Core.Config.ShowGallery, "hide thumbnails");
            await Core.API.RunApiAsync(API.IG_ToggleGallery);
            await Task.Delay(260);
            Check(Core.Config.ShowGallery, "restore thumbnails");
            await Core.API.RunApiAsync(API.IG_OpenPath,Path.Combine(folder,files[0]));
            await Loaded(files[0]);
            for(int i=0;i<26;i++) await Core.API.RunApiAsync(API.IG_ViewNext);
            await Loaded(files[2]);
            for(int i=0;i<20;i++) await Core.API.RunApiAsync(API.IG_ViewPrevious);
            await Loaded(files[0]);
            var right=new KeyEventArgs { Key=Key.Right };
            var left=new KeyEventArgs { Key=Key.Left };
            await Core.API.HandleKeyDownAsync(right);
            await Core.API.HandleKeyDownAsync(right);
            await Core.API.HandleKeyDownAsync(left);
            await Core.API.HandleKeyUpAsync(left);
            await Loaded(files[1]);
            Check(!Core.API.IsQuickBrowsing && PART_Viewer.ShouldLoadFullResolution,"fast reversal restores full resolution");
            Core.Config.BrowsingMode = BrowsingMode.Sequential;
            await Core.API.RunApiAsync(API.IG_ViewNext);
            await Core.API.RunApiAsync(API.IG_ViewNext);
            await Loaded(files[2]);
            Core.Config.BrowsingMode = BrowsingMode.Turbo;
            Core.Config.CacheMaxFiles=0;
            Core.Photos.ClearCache(Core.Photos.Current);
            await Core.API.RunApiAsync(API.IG_ViewPrevious);
            await Loaded(files[1]);
            Check(!Core.Photos.IsCachingEnabled && Core.Photos.CachedCount==0,"disabled cache");
            Core.Config.CacheMaxFiles=4;
            var variants = Path.Combine(root, "formats");
            Directory.CreateDirectory(variants);
            using (var sample = new ImageMagick.MagickImage(Path.Combine(folder,files[0])))
            {
                sample.Resize(320,180);
                foreach (var ext in new[] { "webp", "avif", "jxl" })
                    sample.Write(Path.Combine(variants, $"probe.{ext}"));
            }
            foreach (var ext in new[] { "webp", "avif", "jxl" })
            {
                var variant = $"probe.{ext}";
                await Core.API.RunApiAsync(API.IG_OpenPath,Path.Combine(variants, variant));
                await Loaded(variant);
                Check(PART_Viewer.Photo?.Width == 320 && PART_Viewer.Photo.Height == 180, variant + " full-size decode");
            }
            void KeyPress(Key key, KeyModifiers mods = KeyModifiers.Control) =>
                WorkspaceKey(new KeyEventArgs { Key = key, KeyModifiers = mods });
            var mixed = Path.Combine(root, "山海集");
            Core.Config.FavoriteFolders = [];
            Core.Config.LibraryMasonry = false;
            var first = ActiveTab;
            PART_Viewer.SetZoomFactor(1.25, true);
            KeyPress(Key.T);
            await Task.Delay(200);
            Check(_tabs.Count == 2 && PART_Start.IsVisible && PART_Viewer.Photo == null && Core.Photos.Count == 0, "new tab unloads previous folder");
            await Core.API.RunApiAsync(API.IG_OpenPath, mixed);
            await Loaded("000 潮汐.jpg");
            Check(Core.Photos.Count == 120 && FolderComparer.Equals(ActiveTab.Folder, mixed), "folder tab identity");
            KeyPress(Key.D);
            Check(Starred(mixed) && Core.Config.FavoriteFolders.Length == 1, "favorite current folder");
            Check(await Core.Config.SaveAsync() && File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"lightview.json")).Contains("FavoriteFolders"), "favorite list serialized");
            var second = ActiveTab;
            ToggleLibrary();
            await Task.Delay(1150);
            Check(_library is { Matches: 120, Realized: > 0 and < 80 }, "grid virtualizes 120 entries");
            Capture("grid");
            _library!.SetMode(true);
            await Task.Delay(900);
            Capture("masonry");
            var heights = _library.Surface.Children.Select(c => c.Bounds.Height).Distinct().Count();
            Check(heights >= 3 && _library.Realized < 80, "masonry uses actual ratios");
            _library.Search.Text = "晚霞";
            await Task.Delay(550);
            Check(_library.Matches == 20, "Chinese filename search");
            Escape();
            await Task.Delay(300);
            Check(LibraryHost.IsVisible && _library.Matches == 120, "Escape clears library search first");
            Escape();
            Check(!LibraryHost.IsVisible, "Escape leaves library only");
            ToggleLibrary();
            await Task.Delay(300);
            _library.Search.Text = "不存在的图片";
            await Task.Delay(240);
            Check(_library.Matches == 0 && _library.Realized == 0, "empty result releases cells");
            _library.Search.Text = "";
            await Task.Delay(400);
            _library.Scroll.Offset = new Vector(0, 1600);
            await Task.Delay(550);
            Check(_library.Position > 900 && _library.Realized < 80, "bounded scrolling");
            KeyPress(Key.Tab);
            await Loaded("probe.jxl");
            Check(ActiveTab == first && !LibraryHost.IsVisible && Math.Abs(PART_Viewer.ZoomFactor - 1.25) < .01,
                "restore tab file and manual zoom");
            OpenFavorite(mixed);
            await Loaded("000 潮汐.jpg");
            await Task.Delay(650);
            Check(ActiveTab == second && _tabs.Count == 2 && LibraryHost.IsVisible && _library.Position > 600,
                "favorite reuses tab and restores library scroll");
            _library.Search.Text = "001 ";
            await Task.Delay(350);
            _library.HandleKey(new KeyEventArgs { Key = Key.Enter });
            await Loaded("001 晚霞.jpg");
            Check(!LibraryHost.IsVisible && _library.Realized == 0, "open filtered image and release library");
            KeyPress(Key.W);
            await Loaded("probe.jxl");
            Check(_tabs.Count == 1 && ActiveTab == first, "closing active tab restores neighbor");
            OpenFavorite(mixed);
            await Loaded("000 潮汐.jpg");
            Check(_tabs.Count == 2, "favorite opens separate tab");
            for (int i=0; i<9; i++) KeyPress(Key.Tab);
            await Loaded("probe.jxl");
            Check(Core.Photos.Count == 3 && ActiveTab == first, "rapid switching ignores stale directory scans");
            CloseTab(_tabs[1]);
            NewTab(Path.Combine(mixed, "119 潮汐.jpg"));
            await Loaded("119 潮汐.jpg");
            ToggleLibrary();
            await Task.Delay(700);
            Check(_library.Position > 1000 && _library.Realized < 80, "library opens near active photo");
            _library.Search.Text = "001";
            _library.HandleKey(new KeyEventArgs { Key = Key.Enter, KeyModifiers = KeyModifiers.Control });
            await Loaded("001 晚霞.jpg");
            Check(_tabs.Count == 3 && !LibraryHost.IsVisible, "Ctrl+Enter opens result in a separate tab");
            CloseTab(ActiveTab);
            await Task.Delay(600);
            Check(LibraryHost.IsVisible && _library.Matches == 1 && _library.Query == "001", "restore search when returning to library");
            CloseTab(ActiveTab);
            await Loaded("probe.jxl");
            ToggleFavorite(mixed);
            Core.Config.LibraryMasonry = false;
            Check(_tabs.Count == 1 && !Starred(mixed), "close background tab and remove favorite");
            Check(await Core.Config.SaveAsync() && File.Exists(Path.Combine(AppContext.BaseDirectory,"lightview.json")), "settings saved");
            File.AppendAllText(log,"DONE\n");
        }
        catch (Exception e) { File.AppendAllText(log,e.ToString()); }
        finally
        {
            if (IsEditing) ExitEditor(discard: true);
            App.MainWindow.Close();
        }
    }
}
#endif
