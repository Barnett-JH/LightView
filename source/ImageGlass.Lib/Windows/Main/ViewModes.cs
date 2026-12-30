// LightView contributors. GPL-3.0
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Threading;
using ImageGlass.Common.Types;
using ImageGlass.UI;
using ImageGlass.UI.Windowing;
using System;

namespace ImageGlass.Common.Windows;

public partial class MainWindowView
{
    private readonly DispatcherTimer _hideTimer = new() { Interval = TimeSpan.FromMilliseconds(1400) };
    private bool _floatingBars, _minimalActive, _showTop, _showBottom;
    private const int RevealZone = 16;

    private void AddViewModeItems(ContextMenu menu)
    {
        void Add(string title, string keys, bool value, Action toggle)
        {
            var item = new PhMenuItem
            {
                Header = title, HotkeyText = keys, ToggleType = MenuItemToggleType.CheckBox, IsChecked = value,
            };
            item.Click += (_, _) => toggle();
            menu.Items.Add(item);
        }
        Add("极简模式", "Alt+Z", Core.Config.MinimalView, () => Core.Config.MinimalView = !Core.Config.MinimalView);
        Add("自动隐藏工具栏", "Ctrl+Alt+H", Core.Config.AutoHideBars, () => Core.Config.AutoHideBars = !Core.Config.AutoHideBars);
        var library = new PhMenuItem { Header = "图片库", HotkeyText = "Ctrl+Shift+G" };
        library.Click += (_, _) => ToggleLibrary();
        menu.Items.Add(library);
    }

    internal bool HandleViewShortcut(KeyEventArgs e)
    {
        if (e.Key == Key.Z && e.KeyModifiers == KeyModifiers.Alt)
            Core.Config.MinimalView = !Core.Config.MinimalView;
        else if (e.Key == Key.H && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Alt))
            Core.Config.AutoHideBars = !Core.Config.AutoHideBars;
        else return false;
        e.Handled = true;
        return true;
    }

    // The normal layout and persisted visibility flags remain independent of
    // these overlays. Revealing an edge must never change the fitted image size.
    private void RefreshViewMode()
    {
        bool viewing = PART_Viewer.Photo != null && !PART_Start.IsVisible && !Core.Config.EnableSlideshow;
        bool minimal = viewing && Core.Config.MinimalView;
        bool floating = viewing && !IsEditing && (minimal || Core.Config.AutoHideBars);
        bool changed = minimal != _minimalActive || floating != _floatingBars;
        if (changed)
        {
            _hideTimer.Stop();
            _showTop = _showBottom = false;
            _minimalActive = minimal;
            _floatingBars = floating;
        }

        if (App.MainWindow != null && (minimal || changed))
            App.MainWindow.SetCurrentValue(PhWindow.IsFramelessProperty, minimal || Core.Config.EnableFrameless);

        bool gallery = !PART_Start.IsVisible && !minimal;
        if (PART_Gallery.IsVisible != gallery)
        {
            PART_Gallery.IsVisible = gallery;
            if (gallery && Core.Config.ShowGallery)
            {
                PART_Gallery.ScrollToItem(Core.Photos.CurrentIndex);
                PART_Gallery.RefreshRealizedThumbnails();
            }
        }

        if (changed) UpdateGalleryWidth();
        int normalRow = Config.GetControlLayout(LayoutControl.Toolbar) == LayoutPosition.Top
            ? 0 : PART_Layout.RowDefinitions.Count - 1;
        // Span the layout so a gallery docked at the top does not separate
        // the revealed toolbar from the pointer that opened it.
        Grid.SetRow(PART_Toolbar, floating ? 0 : normalRow);
        Grid.SetRowSpan(PART_Toolbar, floating ? PART_Layout.RowDefinitions.Count : 1);
        PART_Toolbar.VerticalAlignment = floating ? VerticalAlignment.Top : VerticalAlignment.Stretch;
        Grid.SetRow(PART_EditStrip, floating ? 0 : 1);
        PART_EditStrip.VerticalAlignment = floating ? VerticalAlignment.Bottom : VerticalAlignment.Stretch;
        ApplyBars();
    }

    private void ApplyBars()
    {
        PART_Toolbar.IsVisible = !_floatingBars || _showTop;
        UpdateWorkspaceBar();
        RefreshEditStrip();
    }

    private void TrackEdges(object? sender, PointerEventArgs e)
    {
        if (!_floatingBars || !Core.Config.ShowToolbar) return;
        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsLeftButtonPressed || props.IsRightButtonPressed || props.IsMiddleButtonPressed) return;
        RevealEdge(e.GetPosition(this).Y);
    }

    private void RevealEdge(double y)
    {
        if (!_floatingBars) return;
        bool top = y <= RevealZone;
        bool bottom = y >= Bounds.Height - RevealZone;
        if (top || bottom)
        {
            _hideTimer.Stop();
            if (_showTop == top && _showBottom == bottom) return;
            _showTop = top;
            _showBottom = bottom;
            ApplyBars();
        }
        else if (_showTop || _showBottom)
        {
            if ((_showTop && (WorkspaceBar.IsPointerOver || PART_Toolbar.IsPointerOver)) || (_showBottom && PART_EditStrip.IsPointerOver))
                _hideTimer.Stop();
            else if (!_hideTimer.IsEnabled) _hideTimer.Start();
        }
    }

    private void LeftViewer(object? sender, PointerEventArgs e)
    {
        if (_floatingBars && (_showTop || _showBottom)) _hideTimer.Start();
    }

    private void HideBars(object? sender, EventArgs e)
    {
        if (_favorites?.IsOpen == true || PART_Toolbar.HasOpenMenu || PART_Viewer.ContextMenu?.IsOpen == true ||
            _sizesMenu?.IsOpen == true) return;
        _hideTimer.Stop();
        if (WorkspaceBar.IsPointerOver || PART_Toolbar.IsPointerOver || PART_EditStrip.IsPointerOver) return;
        _showTop = _showBottom = false;
        ApplyBars();
    }
}
