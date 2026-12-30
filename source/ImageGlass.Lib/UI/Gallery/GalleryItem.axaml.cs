/*
ImageGlass - A Fast, Seamless Photo Viewer
Copyright (C) 2010 - 2027 DUONG DIEU PHAP
Project homepage: https://imageglass.org

This program is free software: you can redistribute it and/or modify
it under the terms of the GNU General Public License as published by
the Free Software Foundation, either version 3 of the License, or
(at your option) any later version.

This program is distributed in the hope that it will be useful,
but WITHOUT ANY WARRANTY; without even the implied warranty of
MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
GNU General Public License for more details.

You should have received a copy of the GNU General Public License
along with this program.  If not, see <https://www.gnu.org/licenses/>.
*/
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using ImageGlass.Common;
using ImageGlass.Common.Photoing;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace ImageGlass.UI;

public partial class GalleryItem : PhToolButton
{
    private CancellationTokenSource? _thumbnailCts;
    private Photo? _tooltipReadyPhoto;
    private Photo? _boundPhoto;
    // UI thread only. Keep a small back-scroll buffer of thumbnails, not one
    // bitmap per file ever scrolled through. A reused cell pins its new photo.
    private static readonly LinkedList<Photo> _recent = new();
    private static long _recentBytes;
    private const long RecentLimit = 12 * 1024 * 1024;
    public Photo VM => (Photo)DataContext!;



    public GalleryItem()
    {
        InitializeComponent();
        ToolTip.AddToolTipOpeningHandler(this, ToolTip_Opening);
    }


    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        LoadThumbnail();
    }


    protected override void OnUnloaded(RoutedEventArgs e)
    {
        CancelThumbnailLoading();
        BindThumbnail(null);
        base.OnUnloaded(e);
    }

    private void BindThumbnail(Photo? photo)
    {
        if (ReferenceEquals(photo, _boundPhoto)) return;
        RetainThumbnail(photo);
        ReleaseThumbnail(_boundPhoto);
        _boundPhoto = photo;
    }

    internal static void RetainThumbnail(Photo? photo)
    {
        if (photo != null)
        {
            photo.ThumbnailUsers++;
            if (photo.RecentThumbnail != null) DropRecent(photo, unload: false);
        }
    }

    internal static void ReleaseThumbnail(Photo? old)
    {
        if (old != null && --old.ThumbnailUsers == 0 &&
            old.GalleryThumbnail is { } bitmap && !old.IsDisposed)
        {
            old.RecentThumbnail = _recent.AddLast(old);
            old.RecentThumbnailBytes = (long)bitmap.PixelSize.Width * bitmap.PixelSize.Height * 4;
            _recentBytes += old.RecentThumbnailBytes;
            while (_recent.First != null && (_recentBytes > RecentLimit || _recent.Count > 64))
                DropRecent(_recent.First.Value, unload: true);
        }
    }

    private static void DropRecent(Photo photo, bool unload)
    {
        _recent.Remove(photo.RecentThumbnail!);
        photo.RecentThumbnail = null;
        _recentBytes -= photo.RecentThumbnailBytes;
        if (unload && photo.ThumbnailUsers == 0) photo.GalleryThumbnail = null;
    }


    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);

        if (e.Property == DataContextProperty)
        {
            _tooltipReadyPhoto = null;

            // a new container is still detached here (Dpi would be 1); OnLoaded covers it
            if (DataContext is Photo && IsLoaded) LoadThumbnail();
            else
            {
                CancelThumbnailLoading();
                BindThumbnail(null);
            }
        }
    }


    internal async void LoadThumbnail(bool useCache = true)
    {
        CancelThumbnailLoading();
        if (DataContext is not Photo photo) return;
        BindThumbnail(photo);

        _thumbnailCts = new CancellationTokenSource();
        try
        {
            var thumbSize = Core.Config.ThumbnailSize * Dpi * 2;
            var token = _thumbnailCts.Token;
            // Recycled cells can cross the viewport in less than a frame.
            // Give cached thumbnails first priority. Don't start a full decode
            // until this cell still represents the same visible file.
            if (useCache && photo.GalleryThumbnail == null)
            {
                await photo.LoadThumbnailAsync(thumbSize, true, token, cacheOnly: true);
                if (photo.GalleryThumbnail == null)
                    await Task.Delay(90, token);
                while (Core.API.IsQuickBrowsing) await Task.Delay(80, token);
                if (!ReferenceEquals(DataContext, photo) || !IsEffectivelyVisible) return;
            }
            await photo.LoadThumbnailAsync(thumbSize, useCache, token);
        }
        catch (OperationCanceledException) { }
        // async void: a thumbnail failure must never FailFast the process from a worker thread
        catch (Exception ex)
        {
            Debug.WriteLine($"❌❌❌ {nameof(LoadThumbnail)}: {ex.Message}");
        }
    }


    internal void CancelThumbnailLoading()
    {
        _thumbnailCts?.Cancel();
        _thumbnailCts?.Dispose();
        _thumbnailCts = null;
    }


    private async void ToolTip_Opening(object? sender, CancelRoutedEventArgs e)
    {
        if (DataContext is not Photo photo) return;
        if (ReferenceEquals(_tooltipReadyPhoto, photo) || photo.Metadata.FrameCount > 0) return;

        e.Cancel = true;
        await photo.LoadMetadataAsync(true);

        // the gallery suspends the tooltip service while scrolling
        if (!ReferenceEquals(DataContext, photo) || !IsPointerOver || !ToolTip.GetServiceEnabled(this)) return;

        _tooltipReadyPhoto = photo;
        ToolTip.SetIsOpen(this, true);
    }

}
