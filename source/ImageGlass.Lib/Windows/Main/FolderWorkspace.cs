// LightView contributors. GPL-3.0
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using ImageGlass.Common.Photoing;
using ImageGlass.Common.ServiceProviders;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace ImageGlass.Common.Windows;

public partial class MainWindowView
{
    // Inactive tabs never own photos, watchers, decoders or UI trees.
    private sealed class FolderTab
    {
        internal string[] Roots = [];
        internal string File = "";
        internal double Zoom;
        internal bool Library;
        internal string Filter = "";
        internal double Scroll = -1;
        internal string Folder => Roots.FirstOrDefault() ?? "";
    }

    private readonly List<FolderTab> _tabs = [new()];
    private FolderTab ActiveTab => _tabs[_tabIndex];
    private int _tabIndex, _searchRevision;
    private FolderTab? _restoring;
    private PhotoLibrary? _library;
    private Flyout? _favorites;
    private static readonly StringComparer FolderComparer = StringComparer.OrdinalIgnoreCase;

    private void InitWorkspace()
    {
        AddTab.Click += (_, _) => NewTab();
        LibraryButton.Click += (_, _) => ToggleLibrary();
        StarFolder.Click += (_, _) => ToggleFavorite(ActiveTab.Folder);
        FavoriteButton.Click += (_, _) => ShowFavorites();
        TabScroll.PointerWheelChanged += (_, e) =>
        {
            if (TabScroll.Extent.Width <= TabScroll.Viewport.Width) return;
            TabScroll.Offset = new Vector(TabScroll.Offset.X - 104 * e.Delta.Y, 0);
            e.Handled = true;
        };
    }

    private void UpdateWorkspaceBar()
    {
        bool overlay = _floatingBars && !LibraryHost.IsVisible;
        Grid.SetRow(WorkspaceBar, overlay ? 1 : 0);
        PART_Toolbar.Margin = new Thickness(0, overlay ? 42 : 0, 0, 0);
        WorkspaceBar.IsVisible = !IsEditing && !Core.Config.EnableSlideshow &&
            (LibraryHost.IsVisible || (overlay ? _showTop : !Core.Config.EnableFullScreen || PART_Start.IsVisible));
        if (WorkspaceBar.IsVisible && FolderTabs.Children.Count == 0) DrawTabs();
    }

    private void DrawTabs()
    {
        FolderTabs.Children.Clear();
        for (int i = 0; i < _tabs.Count; i++)
        {
            var tab = _tabs[i];
            string name = tab.Folder.Length == 0 ? "新标签页" : FolderName(tab.Folder);
            var selected = i == _tabIndex;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var group = new Border
            {
                Background = Brush.Parse(selected ? "#244957" : "#192E3D"), CornerRadius = new CornerRadius(6),
                BorderBrush = Brush.Parse(selected ? "#56CEBC" : "#304554"),
                BorderThickness = new Thickness(0, 0, 0, 2), Child = row
            };
            var open = new Button
            {
                Content = new TextBlock { Text = name, TextTrimming = TextTrimming.CharacterEllipsis,
                    Foreground = Brush.Parse(selected ? "#D8FFFA" : "#B5CAD9"), MaxWidth = 140, FontSize = 13 },
                Padding = new Thickness(12, 4), Height = 30, BorderThickness = new Thickness(0),
            };
            open.Classes.Add("link");
            ToolTip.SetTip(open, tab.Folder.Length > 0 ? string.Join(Environment.NewLine, tab.Roots) : "打开图片或文件夹");
            open.Click += (_, _) => Activate(tab);
            open.PointerPressed += (_, e) =>
            {
                if (e.GetCurrentPoint(open).Properties.IsMiddleButtonPressed) { CloseTab(tab); e.Handled = true; }
            };
            row.Children.Add(open);
            if (_tabs.Count > 1 || tab.Roots.Length != 0)
            {
                var close = new Button { Content = "×", Width = 26, Height = 30, Padding = new Thickness(5, 0),
                    Foreground = Brush.Parse("#C2D9DE"), BorderThickness = new Thickness(0) };
                close.Classes.Add("link");
                ToolTip.SetTip(close, "关闭标签页  Ctrl+W");
                close.Click += (_, _) => CloseTab(tab);
                row.Children.Add(close);
            }
            FolderTabs.Children.Add(group);
            if (selected) Dispatcher.UIThread.Post(() => group.BringIntoView(), DispatcherPriority.Loaded);
        }
        UpdateStar();
    }

    private static string FolderName(string path)
    {
        var leaf = Path.GetFileName(Path.TrimEndingDirectorySeparator(path));
        return string.IsNullOrEmpty(leaf) ? path : leaf;
    }

    private void BeginFolder(List<string> roots, string? file)
    {
        var tab = ActiveTab;
        if (!ReferenceEquals(_restoring, tab))
        {
            tab.Zoom = 0;
            tab.Filter = "";
            tab.Scroll = -1;
        }
        bool sameHeader = roots.SequenceEqual(tab.Roots, FolderComparer);
        tab.Roots = [.. roots];
        tab.File = file ?? "";
        if (LibraryHost.IsVisible) _library?.Start(tab.Filter, tab.Scroll);
        if (!sameHeader) DrawTabs();
    }

    private void RememberTab()
    {
        var tab = ActiveTab;
        // A queued directory load can still expose the previous tab's photo.
        if (ReferenceEquals(_restoring, tab)) return;
        if (Core.Photos.Current is { IsClipboard: false } current)
        {
            tab.File = current.FilePath;
            tab.Zoom = ReferenceEquals(current, PART_Viewer.Photo) && PART_Viewer.IsManualZoom
                ? PART_Viewer.ZoomFactor : 0;
        }
        if (_library != null && LibraryHost.IsVisible)
        {
            tab.Filter = _library.Query;
            tab.Scroll = _library.Position;
        }
    }

    private void RestoreTabZoom(Photo? photo)
    {
        if (_restoring != ActiveTab) return;
        _restoring = null;
        if (ActiveTab.Zoom > 0 && photo != null && ReferenceEquals(photo, PART_Viewer.Photo)
            && FolderComparer.Equals(ActiveTab.File, photo.FilePath))
            PART_Viewer.SetZoomFactor(ActiveTab.Zoom, true);
    }

    private bool CanChangeTab()
    {
        if (IsEditing || Core.Config.EnableSlideshow || Core.API.IsQuickBrowsing) return false;
        if (PART_Viewer.Photo?.IsClipboard != true) return true;
        _ = PART_Message.ShowAsync("请先保存剪贴板图片，再切换标签页");
        return false;
    }

    private void NewTab(string? path = null)
    {
        if (!CanChangeTab()) return;
        var tab = new FolderTab();
        if (!string.IsNullOrEmpty(path))
        {
            bool folder = Directory.Exists(path);
            tab.Roots = [folder ? path : Path.GetDirectoryName(path)!];
            tab.File = folder ? "" : path;
        }
        _tabs.Add(tab);
        Activate(tab);
    }

    private void Activate(FolderTab tab)
    {
        if (tab == ActiveTab || !_tabs.Contains(tab) || !CanChangeTab()) return;
        RememberTab();
        _tabIndex = _tabs.IndexOf(tab);
        LoadTab();
    }

    private void CloseTab(FolderTab tab)
    {
        int i = _tabs.IndexOf(tab);
        if (i < 0 || !CanChangeTab()) return;
        bool current = i == _tabIndex;
        _tabs.RemoveAt(i);
        if (_tabs.Count == 0) _tabs.Add(new FolderTab());
        if (i < _tabIndex || _tabIndex == _tabs.Count) _tabIndex--;
        if (current) LoadTab();
        else DrawTabs();
    }

    private void LoadTab()
    {
        ++_searchRevision;
        ++_viewTicket;
        Core.FileSearchProvider.CancelSearching();
        Core.Photos.CancelCaching();
        AppAPIProvider.SetFileWatcher(false);
        _library?.Stop();
        PART_Viewer.UnloadPhoto();
        var tab = ActiveTab;
        _restoring = tab;
        var roots = tab.Roots.Where(Directory.Exists).ToArray();
        bool empty = roots.Length == 0;
        if (empty)
        {
            Core.Photos.Clear();
            _restoring = null;
            _ = PART_Viewer.SetPhotoAsync(null);
            ShowStartPage(true);
        }
        else
        {
            if (!File.Exists(tab.File)) { tab.File = ""; tab.Zoom = 0; }
            PrepareLoadPhotoList(roots, tab.File, true, true);
        }
        SetLibrary(!empty && tab.Library, switching: true);
        DrawTabs();
        RefreshViewMode();
        if (empty && tab.Roots.Length != 0) PART_StartTip.Text = "原文件夹已移走或无法访问，请重新打开";
        else if (empty) OnIgLanguageChanged();
        if (!LibraryHost.IsVisible) PART_Viewer.Focus();
    }

    private void ToggleLibrary()
    {
        if (IsEditing || Core.Config.EnableSlideshow) return;
        SetLibrary(!LibraryHost.IsVisible);
    }

    private void SetLibrary(bool visible, bool switching = false)
    {
        if (visible)
        {
            if (_library == null)
            {
                _library = new PhotoLibrary();
                LibraryHost.Child = _library;
                _library.Open += (photo, separate) =>
                {
                    if (separate) { NewTab(photo.FilePath); return; }
                    int index = Core.Photos.IndexOf(photo.FilePath);
                    if (index < 0) return;
                    SetLibrary(false);
                    Core.API.IG_ViewByIndex(index);
                };
                _library.PickFolder += async () => await PickLibraryFolder();
            }
            Core.Photos.CancelCaching();
            if (!switching) _library.Start(ActiveTab.Filter, ActiveTab.Scroll);
        }
        else
        {
            if (!switching && LibraryHost.IsVisible) RememberTab();
            _library?.Stop();
        }

        ActiveTab.Library = visible;
        LibraryHost.IsVisible = visible;
        PART_Layout.IsEnabled = !visible;
        PART_EditStrip.IsEnabled = !visible;
        LibraryLabel.Text = visible ? "返回看图" : "图片库";
        UpdateWorkspaceBar();
        if (visible) _library!.Focus();
        else if (!switching)
        {
            PART_Viewer.Focus();
            if (Core.Photos.CurrentIndex >= 0) Core.Photos.RequestCacheAround(Core.Photos.CurrentIndex);
        }
    }

    private async Task PickLibraryFolder()
    {
        var folders = await App.MainWindow.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "选择图片文件夹" });
        if (folders.Count > 0 && folders[0].TryGetLocalPath() is { } path)
            Core.API.IG_OpenPath(path);
    }

    private bool Starred(string path) => Core.Config.FavoriteFolders.Contains(path, FolderComparer);

    private void UpdateStar()
    {
        StarFolder.IsEnabled = ActiveTab.Folder.Length != 0;
        StarFolder.Content = Starred(ActiveTab.Folder) ? "★" : "☆";
    }

    private void ToggleFavorite(string path)
    {
        if (path.Length == 0) return;
        var folders = Core.Config.FavoriteFolders;
        Core.Config.FavoriteFolders = Starred(path)
            ? folders.Where(x => !FolderComparer.Equals(x, path)).ToArray()
            : [.. folders, path];
        UpdateStar();
    }

    private void OpenFavorite(string path)
    {
        if (!Directory.Exists(path))
        {
            ShowFavorites("文件夹暂时不可用，收藏已保留");
            return;
        }
        _favorites?.Hide();
        var existing = _tabs.FirstOrDefault(t => FolderComparer.Equals(t.Folder, path));
        if (existing != null) Activate(existing);
        else if (ActiveTab.Roots.Length == 0) Core.API.IG_OpenPath(path);
        else NewTab(path);
    }

    private void ShowFavorites(string? error = null)
    {
        _favorites ??= new Flyout();
        var content = new StackPanel { Width = Math.Min(340, Math.Max(225, Bounds.Width - 56)), Spacing = 8 };
        content.Children.Add(new TextBlock { Text = error ?? "收藏的文件夹", FontWeight = FontWeight.SemiBold });
        var list = new StackPanel { Spacing = 5 };
        if (Core.Config.FavoriteFolders.Length == 0)
            list.Children.Add(new TextBlock { Text = "打开图片后点击 ☆ 即可收藏当前文件夹。", TextWrapping = TextWrapping.Wrap });
        foreach (var path in Core.Config.FavoriteFolders)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            var info = new StackPanel { Spacing = 2 };
            info.Children.Add(new TextBlock { Text = FolderName(path), TextTrimming = TextTrimming.CharacterEllipsis });
            info.Children.Add(new TextBlock { Text = path, FontSize = 11, Opacity = .72, TextTrimming = TextTrimming.CharacterEllipsis });
            var open = new Button { Content = info, HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch };
            ToolTip.SetTip(open, path);
            open.Click += (_, _) => OpenFavorite(path);
            var remove = new Button { Content = "×", Margin = new Thickness(5,0,0,0) };
            ToolTip.SetTip(remove, "从收藏夹移除");
            remove.Click += (_, _) => { ToggleFavorite(path); ShowFavorites(); };
            Grid.SetColumn(remove, 1);
            row.Children.Add(open);
            row.Children.Add(remove);
            list.Children.Add(row);
        }
        content.Children.Add(new ScrollViewer { Content = list, MaxHeight = Math.Max(100, Bounds.Height * .55) });
        _favorites.Content = content;
        if (!_favorites.IsOpen) _favorites.ShowAt(FavoriteButton);
    }

    internal bool WorkspaceKey(KeyEventArgs e)
    {
        bool ctrl = e.KeyModifiers == KeyModifiers.Control;
        bool shift = e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift);
        if (ctrl && e.Key == Key.T) NewTab();
        else if (ctrl && e.Key == Key.W && (_tabs.Count > 1 || ActiveTab.Roots.Length != 0)) CloseTab(ActiveTab);
        else if ((ctrl || shift) && e.Key == Key.Tab)
            Activate(_tabs[(_tabIndex + (shift ? -1 : 1) + _tabs.Count) % _tabs.Count]);
        else if (ctrl && e.Key == Key.D) ToggleFavorite(ActiveTab.Folder);
        else if (shift && e.Key == Key.G) ToggleLibrary();
        else if (LibraryHost.IsVisible)
        {
            if (e.Key == Key.Escape)
            {
                if (_library != null && !string.IsNullOrEmpty(_library.Search.Text))
                    _library.Search.Text = "";
                else SetLibrary(false);
                e.Handled = true;
            }
            else _library?.HandleKey(e);
            return true;
        }
        else return false;
        return e.Handled = true;
    }
}
