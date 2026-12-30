// LightView contributors. GPL-3.0
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using ImageGlass.Common.Photoing;
using ImageGlass.UI;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ImageGlass.Common.Windows;

public partial class PhotoLibrary : UserControl
{
    // Each column is sorted by Y so scrolling only visits the viewport plus
    // one overscan band, regardless of the total number of files.
    private readonly record struct Slot(int Index, Rect Rect);
    private List<Slot>[] _columns = [];
    private readonly List<Photo> _items = [];
    private readonly Dictionary<Photo, double> _ratios = [];
    private readonly Dictionary<Photo, Cell> _cells = [];
    private readonly DispatcherTimer _layout = new() { Interval = TimeSpan.FromMilliseconds(85) };
    private readonly DispatcherTimer _filter = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private bool _active, _scrollQueued;
    private int _selected;
    private double _width;
    private double? _restore;
    private const int Gap = 10;
    internal string Query => Search.Text?.Trim() ?? "";
    internal double Position => Scroll.Offset.Y;
    internal int Realized => _cells.Count;
    internal int Matches => _items.Count;
    internal event Action<Photo, bool>? Open;
    internal event Action? PickFolder;

    public PhotoLibrary()
    {
        InitializeComponent();
        GridMode.Click += (_, _) => SetMode(false);
        FlowMode.Click += (_, _) => SetMode(true);
        Browse.Click += (_, _) => PickFolder?.Invoke();
        _layout.Tick += (_, _) => { _layout.Stop(); Relayout(true); };
        _filter.Tick += (_, _) => { _filter.Stop(); Refresh(); };
        Search.TextChanged += (_, _) =>
        {
            if (!_active || StringComparer.Ordinal.Equals(Query, _lastQuery)) return;
            _restore = 0;
            _filter.Stop();
            _filter.Start();
        };
        Scroll.SizeChanged += (_, _) => Relayout(true);
        Scroll.ScrollChanged += (_, _) => QueueRender();
    }

    private string _lastQuery = "";
    internal void Start(string query, double scroll)
    {
        Stop();
        Search.Text = _lastQuery = query;
        _restore = scroll;
        _active = true;
        Core.Photos.Items.CollectionChanged += ItemsChanged;
        Refresh();
    }

    internal void Stop()
    {
        if (!_active) return;
        _active = false;
        Core.Photos.Items.CollectionChanged -= ItemsChanged;
        _layout.Stop();
        _filter.Stop();
        foreach (var cell in _cells.Values) cell.Release();
        _cells.Clear();
        Surface.Children.Clear();
        _columns = [];
        _ratios.Clear();
        _items.Clear();
        Surface.Height = 0;
    }

    private void ItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (_active && !_filter.IsEnabled) _filter.Start();
    }

    internal void SetMode(bool masonry)
    {
        Core.Config.LibraryMasonry = masonry;
        Relayout(true);
        Focus();
    }

    internal void Refresh()
    {
        if (!_active) return;
        _filter.Stop();
        _lastQuery = Query;
        _items.Clear();
        foreach (var p in Core.Photos.Items)
        {
            if (_lastQuery.Length != 0 && !p.Metadata.FileName.Contains(_lastQuery, StringComparison.OrdinalIgnoreCase)) continue;
            _items.Add(p);
        }
        _selected = Math.Max(0, _items.FindIndex(p => p.IsCurrent));
        Total.Text = $"图片库  ·  {_items.Count:N0}";
        Empty.IsVisible = _items.Count == 0;
        Empty.Text = _lastQuery.Length > 0 ? "没有匹配的图片" : "此处没有图片，请打开其他文件夹";
        Relayout(false);
    }

    private void Relayout(bool preserve)
    {
        if (!_active) return;
        _layout.Stop();
        var width = Scroll.Bounds.Width;
        if (width < 1) return;
        double offset = Position;
        int anchor = -1;
        double delta = 0;
        if (preserve && _columns.Length != 0 && offset > 0)
        {
            foreach (var column in _columns)
            {
                int i = FirstVisible(column, offset);
                if (i == column.Count) continue;
                var slot = column[i];
                anchor = slot.Index;
                delta = offset - slot.Rect.Y;
                break;
            }
        }
        bool flow = Core.Config.LibraryMasonry;
        FlowMode.Classes.Set("mode", flow);
        GridMode.Classes.Set("mode", !flow);
        int count = Math.Max(1, (int)((width - 20) / 178));
        _width = Math.Max(40, Math.Floor((width - 24 - (count + 1) * Gap) / count));
        _columns = new List<Slot>[count];
        var heights = new double[count];
        for (int c = 0; c < count; c++) _columns[c] = [];
        for (int index = 0; index < _items.Count; index++)
        {
            int col = index % count;
            double h = Math.Round(_width * .72);
            if (flow)
            {
                col = 0;
                for (int j = 1; j < count; j++)
                    if (heights[j] < heights[col]) col = j;
                var photo = _items[index];
                double ratio = _ratios.GetValueOrDefault(photo, 0);
                if (ratio == 0 && photo.GalleryThumbnail is { } thumb && thumb.PixelSize.Width > 0)
                    ratio = (double)thumb.PixelSize.Height / thumb.PixelSize.Width;
                if (ratio == 0 && photo.Metadata.Width > 0) ratio = (double)photo.Metadata.Height / photo.Metadata.Width;
                h = Math.Round(_width * Math.Clamp(ratio > 0 ? ratio : .75, .35, 2.4));
            }
            var rect = new Rect(14 + col * (_width + Gap), heights[col], _width, h + 36);
            if (_restore == -1 && index == _selected)
                offset = Math.Max(0, rect.Center.Y - Scroll.Bounds.Height / 2);
            _columns[col].Add(new Slot(index, rect));
            heights[col] = rect.Bottom + Gap;
            if (index == anchor) offset = rect.Y + delta;
        }
        Surface.Height = heights.Max();
        if (_items.Count > 0 && _restore is { } target)
        {
            if (target >= 0) offset = target;
            _restore = null;
        }
        Scroll.Offset = new Vector(0, Math.Max(0, offset));
        // A changed extent is applied by ScrollViewer at the next layout pass.
        if (offset > 0 && Math.Abs(Position - offset) > 1)
        {
            var layout = _columns;
            Dispatcher.UIThread.Post(() =>
            {
                if (_active && layout == _columns) Scroll.Offset = new Vector(0, offset);
            }, DispatcherPriority.Loaded);
        }
        RenderCells();
    }

    private static int FirstVisible(List<Slot> column, double top)
    {
        int lo = 0, hi = column.Count;
        while (lo < hi)
        {
            int mid = lo + (hi - lo) / 2;
            if (column[mid].Rect.Bottom < top) lo = mid + 1;
            else hi = mid;
        }
        return lo;
    }

    private void QueueRender()
    {
        if (!_active || _scrollQueued) return;
        _scrollQueued = true;
        Dispatcher.UIThread.Post(() => { _scrollQueued = false; RenderCells(); }, DispatcherPriority.Render);
    }

    private void RenderCells()
    {
        if (!_active) return;
        double start = Position - 160, end = Position + Scroll.Bounds.Height + 160;
        var needed = new Dictionary<Photo, Slot>();
        foreach (var col in _columns)
        {
            for (int i = FirstVisible(col, start); i < col.Count && col[i].Rect.Top < end; i++)
                needed[_items[col[i].Index]] = col[i];
        }
        var spare = new Stack<Cell>();
        foreach (var (photo, cell) in _cells)
        {
            if (needed.ContainsKey(photo)) continue;
            cell.Release();
            _cells.Remove(photo);
            spare.Push(cell);
        }
        foreach (var (photo, slot) in needed)
        {
            if (!_cells.TryGetValue(photo, out var cell))
            {
                if (!spare.TryPop(out cell))
                {
                    cell = new Cell(this);
                    Surface.Children.Add(cell.Button);
                }
                _cells.Add(photo, cell);
                cell.Show(photo);
            }
            cell.Place(slot.Rect, slot.Index == _selected);
        }
        foreach (var cell in spare) Surface.Children.Remove(cell.Button);
        Summary.Text = _items.Count == 0 ? "" : $"{_selected+1} / {_items.Count}     {_items[_selected].Metadata.FileName}";
    }

    private void AcceptRatio(Photo photo, double ratio)
    {
        if (_ratios.TryGetValue(photo, out var old) && Math.Abs(old - ratio) < .012) return;
        _ratios[photo] = ratio;
        if (Core.Config.LibraryMasonry && !_layout.IsEnabled) _layout.Start();
    }

    internal void HandleKey(KeyEventArgs e)
    {
        if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control)
        {
            Search.Focus();
            Search.SelectAll();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Enter)
        {
            if (_filter.IsEnabled || Query != _lastQuery) Refresh();
            if (_items.Count > 0) Open?.Invoke(_items[_selected], e.KeyModifiers.HasFlag(KeyModifiers.Control));
            e.Handled = true;
            return;
        }
        if (e.Source is TextBox || _items.Count == 0 || _columns.Length == 0) return;
        int next = e.Key switch
        {
            Key.Left => _selected - 1, Key.Right => _selected + 1,
            Key.Up => _selected - _columns.Length, Key.Down => _selected + _columns.Length,
            Key.Home => 0, Key.End => _items.Count - 1, _ => -1
        };
        if (next < 0) return;
        _selected = Math.Min(next, _items.Count-1);
        foreach (var column in _columns)
        {
            int i = column.FindIndex(s => s.Index == _selected);
            if (i < 0) continue;
            var rect = column[i].Rect;
            if (rect.Y < Position) Scroll.Offset = new Vector(0, rect.Y);
            else if (rect.Bottom > Position + Scroll.Bounds.Height)
                Scroll.Offset = new Vector(0, rect.Bottom - Scroll.Bounds.Height);
            break;
        }
        RenderCells();
        e.Handled = true;
    }

    private sealed class Cell
    {
        private readonly PhotoLibrary _owner;
        private readonly Image _image = new() { Stretch = Stretch.UniformToFill, ClipToBounds = true };
        private readonly TextBlock _title = new() { Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 12, Margin = new Thickness(9, 7) };
        private Photo? _photo;
        private CancellationTokenSource? _request;
        internal readonly Button Button = new()
        {
            Padding = new Thickness(0), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2),
            ClipToBounds = true, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch, Focusable = false
        };

        internal Cell(PhotoLibrary owner)
        {
            _owner = owner;
            var tile = new Grid { RowDefinitions = new RowDefinitions("*,32") };
            tile.Children.Add(_image);
            Grid.SetRow(_title, 1);
            tile.Children.Add(_title);
            Button.Content = tile;
            Button.Classes.Add("tile");
            Button.Click += (_, _) => { if (_photo != null) owner.Open?.Invoke(_photo, false); };
            Button.PointerPressed += (_, e) =>
            {
                if (_photo != null && e.GetCurrentPoint(Button).Properties.IsMiddleButtonPressed)
                {
                    e.Handled = true;
                    owner.Open?.Invoke(_photo, true);
                }
            };
        }

        internal void Place(Rect bounds, bool selected)
        {
            Button.Width = bounds.Width;
            Button.Height = bounds.Height;
            Button.Classes.Set("chosen", selected);
            Canvas.SetLeft(Button, bounds.X);
            Canvas.SetTop(Button, bounds.Y);
        }

        internal void Release()
        {
            _request?.Cancel();
            _request?.Dispose();
            _request = null;
            _image.Source = null;
            if (_photo != null)
            {
                _photo.PropertyChanged -= OnPhotoChanged;
                GalleryItem.ReleaseThumbnail(_photo);
                _photo = null;
            }
        }

        private void OnPhotoChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(Photo.GalleryThumbnail) && ReferenceEquals(sender, _photo)) Update();
        }

        private void Update()
        {
            if (_photo == null) return;
            var bmp = _photo.GalleryThumbnail;
            _image.Source = bmp;
            if (bmp != null && bmp.PixelSize.Width > 0)
                _owner.AcceptRatio(_photo, (double)bmp.PixelSize.Height / bmp.PixelSize.Width);
        }

        internal async void Show(Photo photo)
        {
            _photo = photo;
            GalleryItem.RetainThumbnail(photo);
            photo.PropertyChanged += OnPhotoChanged;
            _title.Text = Path.GetFileName(photo.FilePath);
            ToolTip.SetTip(Button, photo.FilePath);
            Update();
            _request = new CancellationTokenSource();
            var token = _request.Token;
            try
            {
                // Throttle recycled cells before sending them to the shared decoder.
                await Task.Delay(65, token);
                var size = Math.Clamp((int)Math.Ceiling(_owner._width * App.MainWindow.RenderScaling / 64) * 64, 192, 512);
                if (photo.GalleryThumbnail is { } cached && Math.Max(cached.PixelSize.Width, cached.PixelSize.Height) >= size) return;
                await photo.LoadThumbnailAsync(size, true, token);
            }
            catch (OperationCanceledException) { }
            catch (Exception ex) { Debug.WriteLine(ex.Message); }
        }
    }
}
