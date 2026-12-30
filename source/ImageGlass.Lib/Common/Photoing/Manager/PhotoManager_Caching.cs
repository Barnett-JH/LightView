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
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace ImageGlass.Common.Photoing;

public partial class PhotoManager
{
    private CancellationTokenSource? _cacheCts;
    private readonly Lock _cacheLock = new();
    // A canceled native decode can still complete. Bound competing passes to one.
    private readonly SemaphoreSlim _prefetchGate = new(1, 1);
    private int _previousCenter = -1;

    /// <summary>
    /// Indexes of photos the caching logic decoded; the current photo is NOT among them.
    /// </summary>
    private readonly HashSet<int> _cachedIndexes = [];


    #region Debug properties

    /// <summary>
    /// Gets the number of photos currently held in cache.
    /// </summary>
    public int CachedCount
    {
        get
        {
            lock (_cacheLock) return _cachedIndexes.Count;
        }
    }

    /// <summary>
    /// Gets the estimated total cached memory in MB (includes the current photo).
    /// </summary>
    public double CachedMemoryMb
    {
        get
        {
            var bytes = EstimateCachedMemory(CurrentIndex);
            return Math.Round(bytes / (1024.0 * 1024.0), 1);
        }
    }

    /// <summary>
    /// Gets a snapshot of the currently cached indexes for debug display.
    /// </summary>
    public int[] CachedIndexSnapshot
    {
        get
        {
            lock (_cacheLock) return [.. _cachedIndexes];
        }
    }

    #endregion // Debug properties


    /// <summary>
    /// Whether photo caching runs at all: zeroing any one budget turns it off.
    /// </summary>
    public bool IsCachingEnabled => Core.Config.CacheMaxFiles > 0
        && Core.Config.CacheMaxMemoryInMb > 0
        && Core.Config.CacheMaxFileSizeInMb > 0
        && Core.Config.CacheMaxDimension > 0;


    /// <summary>
    /// Starts a background cache pass around the given center index, cancelling any pass already running.
    /// </summary>
    public void RequestCacheAround(int centerIndex)
    {
        // skip caching during quick browsing (user is holding arrow keys)
        if (Core.API.IsQuickBrowsing) return;

        CancellationToken token;
        lock (_cacheLock)
        {
            _cacheCts?.Cancel();
            _cacheCts?.Dispose();
            _cacheCts = new CancellationTokenSource();
            token = _cacheCts.Token;
        }

        // a slideshow preloads its next image even when general caching is off (budget = 0)
        var isSlideshow = Core.Slideshow?.IsRunning == true;

        if (!isSlideshow && !IsCachingEnabled) return;

        var previous = Interlocked.Exchange(ref _previousCenter, centerIndex);
        var backwards = previous >= 0 && (centerIndex == previous - 1
            || (previous == 0 && centerIndex == (int)Count - 1));
        _ = Task.Run(async () =>
        {
            try
            {
                await _prefetchGate.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    if (!token.IsCancellationRequested)
                        await RunCacheAroundAsync(centerIndex, isSlideshow, backwards, token).ConfigureAwait(false);
                }
                finally { _prefetchGate.Release(); }
            }
            catch (OperationCanceledException) { }
        }, token);
    }


    /// <summary>
    /// Cancels any in-progress caching operation.
    /// </summary>
    public void CancelCaching()
    {
        lock (_cacheLock)
        {
            _cacheCts?.Cancel();
            _cacheCts?.Dispose();
            _cacheCts = null;
        }
    }


    /// <summary>
    /// Unloads every decoded photo and resets tracking.
    /// </summary>
    /// <param name="excludePhoto">A photo to leave decoded, e.g. one carried over into a rebuilt list.</param>
    public void ClearCache(Photo? excludePhoto = null)
    {
        CancelCaching();
        Interlocked.Exchange(ref _previousCenter, -1);

        lock (_cacheLock)
        {
            _cachedIndexes.Clear();
        }

        UnloadPhotosOutside([], excludePhoto);
    }


    /// <summary>
    /// Unloads every decoded photo whose index is not in <paramref name="keepIndexes"/>.
    /// </summary>
    /// <param name="keepIndexes">Indexes that must stay decoded.</param>
    /// <param name="excludePhoto">An extra photo to leave decoded, matched by reference.</param>
    /// <param name="keepCurrent">
    /// Re-reads <see cref="CurrentIndex"/> per item, so navigating mid-sweep cannot unload the viewer's photo.
    /// </param>
    /// <remarks>
    /// Walks the whole list: a pass cancelled mid-load leaves photos decoded but untracked, and nothing else frees them.
    /// </remarks>
    private void UnloadPhotosOutside(HashSet<int> keepIndexes, Photo? excludePhoto, bool keepCurrent = false)
    {
        // Only snapshot eviction candidates. A long folder typically has a
        // handful of resident bitmaps, never allocate one slot per file here.
        List<Photo>? evictions = null;
        lock (_lock)
        {
            for (int i = 0; i < Items.Count; i++)
            {
                var item = Items[i];
                if (item.State != PhotoState.Loaded || keepIndexes.Contains(i)
                    || ReferenceEquals(item, excludePhoto) || (keepCurrent && item.IsCurrent)) continue;
                (evictions ??= []).Add(item);
            }
        }

        if (evictions is null) return;
        foreach (var photo in evictions)
        {
            if (photo.State != PhotoState.Loaded || (keepCurrent && photo.IsCurrent)) continue;
            photo.Unload();
        }
    }


    /// <summary>
    /// Marks a photo as cache-owned as soon as it is decoded.
    /// </summary>
    private void TrackCached(int index)
    {
        lock (_cacheLock)
        {
            _cachedIndexes.Add(index);
        }
    }


    /// <summary>
    /// Unloads the cached photo at the specified index if it was loaded by caching.
    /// </summary>
    public void InvalidateCacheAt(int index)
    {
        lock (_cacheLock)
        {
            if (!_cachedIndexes.Remove(index)) return;
        }

        Get(index)?.Unload();
    }


    /// <summary>
    /// Unloads the cached photo by file path if it was loaded by caching.
    /// </summary>
    public void InvalidateCacheAt(string filePath)
    {
        var index = IndexOf(filePath);
        if (index >= 0) InvalidateCacheAt(index);
    }


    /// <summary>
    /// Core caching loop: expands outward from the center until the memory budget is spent or the list runs out.
    /// </summary>
    private async Task RunCacheAroundAsync(int centerIndex, bool isSlideshow, bool backwards, CancellationToken token)
    {
        try
        {
            var maxFiles = Core.Config.CacheMaxFiles;
            var maxMemoryBytes = (long)Core.Config.CacheMaxMemoryInMb * 1024L * 1024L;
            var maxFileSizeBytes = (long)(Core.Config.CacheMaxFileSizeInMb * 1024.0 * 1024.0);
            var maxDimension = Core.Config.CacheMaxDimension;
            var totalCount = (int)Count;

            if (totalCount == 0 || centerIndex < 0) return;

            // Lazy iteration costs only the requested look-ahead, even in large folders.
            var canLoop = isSlideshow ? Core.Config.EnableLoopSlideshow : Core.Config.EnableLoopBackNavigation;
            var indexes = Neighbors(centerIndex, totalCount, backwards, isSlideshow, canLoop);

            // On a large jump, release the old neighborhood before decoding
            // the new one. Only scan resident indices, not the whole folder.
            if (!isSlideshow)
            {
                foreach (var old in CachedIndexSnapshot)
                {
                    if (token.IsCancellationRequested || centerIndex != CurrentIndex) return;
                    int distance = Math.Abs(old - centerIndex);
                    if (canLoop && distance < totalCount) distance = Math.Min(distance, totalCount - distance);
                    if (distance <= maxFiles || Get(old) is not { IsCurrent: false, State: PhotoState.Loaded } stale)
                        continue;
                    lock (_cacheLock)
                    {
                        if (token.IsCancellationRequested || stale.IsCurrent || !_cachedIndexes.Remove(old)) continue;
                    }
                    if (!stale.IsCurrent) stale.Unload();
                }
            }

            // the next slideshow image ignores the budget and the caps, to keep transitions seamless
            var guaranteedIndex = isSlideshow ? GetForwardIndex(centerIndex, totalCount, canLoop) : -1;

            // Recount each retained photo only once, including its display frame.
            var currentPhoto = Get(centerIndex);
            var usedMemory = currentPhoto is null ? 0L : EstimatePhotoMemory(currentPhoto);

            var newCachedSet = new HashSet<int>();
            bool expanded = false;

            foreach (var idx in indexes)
            {
                if (token.IsCancellationRequested || centerIndex != CurrentIndex) return;

                // the user can start holding a navigation key mid-pass
                if (Core.API.IsQuickBrowsing) return;

                var photo = Get(idx);
                if (photo is null) continue;

                var isGuaranteed = idx == guaranteedIndex;

                if (!isGuaranteed && (!IsCachingEnabled || newCachedSet.Count >= maxFiles)) break;

                // Give sustained forward navigation priority over rebuilding
                // the reverse cache. Fill the remainder once browsing settles.
                if (!expanded && !isSlideshow && newCachedSet.Count >= 2 && photo.State != PhotoState.Loaded)
                {
                    expanded = true;
                    await Task.Delay(110, token).ConfigureAwait(false);
                    if (token.IsCancellationRequested || centerIndex != CurrentIndex) return;
                }

                // already decoded, by an earlier pass or by the viewer
                if (photo.State == PhotoState.Loaded)
                {
                    var photoMem = EstimatePhotoMemory(photo);
                    if (!isGuaranteed && usedMemory + photoMem > maxMemoryBytes) break;

                    usedMemory += photoMem;
                    newCachedSet.Add(idx);
                    usedMemory += await PrepareForDisplayAsync(photo, usedMemory, maxMemoryBytes, isGuaranteed, token);
                    continue;
                }

                // loading the viewer's own photo would cancel its in-flight load
                if (idx == CurrentIndex)
                {
                    newCachedSet.Add(idx);
                    continue;
                }

                // decode under the same policy the viewer uses, or a cache hit later serves it wrong
                photo.ReadOptions = PhotoReadOptions.FromConfig(photo.GetDefaultFrameIndex());

                if (!isSlideshow)
                {
                    if (maxFileSizeBytes > 0 && !SatisfiesFileSizeLimit(photo.FilePath, maxFileSizeBytes))
                    {
                        continue;
                    }

                    // the dimension cap needs real metadata, hence the load
                    if (maxDimension > 0)
                    {
                        await photo.LoadMetadataAsync(useCache: true, token: token);
                        if (token.IsCancellationRequested) return;

                        // cap what the decode will produce, not the sensor it came from
                        var (decodeW, decodeH) = photo.EstimatedDecodeSize;
                        if (decodeW > maxDimension || decodeH > maxDimension)
                        {
                            continue;
                        }
                    }
                }
                else
                {
                    // the caps do not apply to a look-ahead, but the estimate below still needs metadata
                    await photo.LoadMetadataAsync(useCache: true, token: token);
                    if (token.IsCancellationRequested) return;
                }

                // only the guaranteed image may exceed the budget; anything else ends the pass
                var estimatedMem = EstimatePhotoMemoryFromMetadata(photo);
                if (!isGuaranteed && usedMemory + estimatedMem > maxMemoryBytes) break;

                if (token.IsCancellationRequested || centerIndex != CurrentIndex) return;
                await photo.LoadAsync(useCache: true, skipLoadingEvent: true);

                // track before the cancel check: an untracked decoded photo escapes eviction forever
                TrackCached(idx);
                if (token.IsCancellationRequested) return;

                // charge the real depth: the 8 bytes/px estimate lets an RgbaF32 decode overshoot the budget
                var decodedMem = EstimatePhotoMemory(photo);
                var cost = decodedMem > 0 ? decodedMem : estimatedMem;
                if (!isGuaranteed && cost > maxMemoryBytes - usedMemory) break;
                usedMemory += cost;
                newCachedSet.Add(idx);
                usedMemory += await PrepareForDisplayAsync(photo, usedMemory, maxMemoryBytes, isGuaranteed, token);
            }

            if (token.IsCancellationRequested) return;

            lock (_cacheLock)
            {
                _cachedIndexes.Clear();
                foreach (var idx in newCachedSet)
                {
                    _cachedIndexes.Add(idx);
                }
            }

            // evict whatever the budget did not keep, whichever codec decoded it; the viewer owns center/current
            var keepIndexes = new HashSet<int>(newCachedSet) { centerIndex, CurrentIndex };
            UnloadPhotosOutside(keepIndexes, null, keepCurrent: true);
        }
        catch (OperationCanceledException) { /* expected on navigation */ }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"❌❌❌ RunCacheAroundAsync: {ex.Message}");
        }
    }


    /// <summary>
    /// Prefer the next two frames in the direction of travel, then one
    /// behind. Opposite fronts never meet twice, even in a two-photo folder.
    /// </summary>
    internal static IEnumerable<int> Neighbors(int center, int count, bool backwards, bool slideshow, bool loop)
    {
        if (count < 2 || center < 0 || center >= count) yield break;
        int dir = backwards && !slideshow ? -1 : 1;
        int ahead = 0, behind = 0;
        int forwardLimit = dir == 1 ? count - 1 - center : center;
        int reverseLimit = count - 1 - forwardLimit;
        while (ahead + behind < count - 1)
        {
            bool forward = slideshow || ahead < 2L * (behind + 1);
            if (!loop)
            {
                if (ahead == forwardLimit)
                {
                    if (slideshow) yield break;
                    forward = false;
                }
                else if (behind == reverseLimit) forward = true;
            }
            long index = (long)center + dir * (forward ? ++ahead : -(++behind));
            yield return (int)((index + count) % count);
        }
    }


    /// <summary>
    /// Index of the next image forward, or <c>-1</c> at the end of a non-looping list.
    /// </summary>
    private static int GetForwardIndex(int centerIndex, int totalCount, bool canLoop)
    {
        var raw = centerIndex + 1;
        if (canLoop) return BHelper.ComputeIndexInRange(raw, (uint)totalCount, true);
        return raw < totalCount ? raw : -1;
    }


    /// <summary>
    /// Checks if the file size is within the allowed caching limit.
    /// </summary>
    private static bool SatisfiesFileSizeLimit(string filePath, long maxFileSizeBytes)
    {
        try
        {
            var fi = new FileInfo(filePath);
            return fi.Length <= maxFileSizeBytes;
        }
        catch
        {
            return false;
        }
    }


    /// <summary>
    /// Color-manages a cached photo ahead of its view when the budget has room, returning the bytes that added.
    /// </summary>
    private static async Task<long> PrepareForDisplayAsync(Photo photo, long usedMemory, long maxMemoryBytes,
        bool isGuaranteed, CancellationToken token)
    {
        if (token.IsCancellationRequested) return 0;

        // the main viewer renders HDR exactly when this setting says so
        var pass = DisplayColorPass.For(photo.Metadata, Core.Config.EnableHdrToneMapping);
        if (pass.IsNoOp) return 0;

        // tone mapping ends in 8-bit, a profile conversion keeps the decoded depth
        var bytesPerPixel = pass.IsHdr ? 4 : photo.BytesPerPixel;
        var displayBytes = (long)photo.Width * photo.Height * bytesPerPixel;
        if (!isGuaranteed && usedMemory + displayBytes > maxMemoryBytes) return 0;

        var bytesBefore = photo.DisplayFrameBytes;
        await photo.PrepareDisplayFrameAsync(pass, token);

        return photo.DisplayFrameBytes - bytesBefore;
    }


    /// <summary>
    /// Real memory footprint of a loaded photo from its decoded pixel depth; <c>0</c> when not loaded.
    /// </summary>
    private static long EstimatePhotoMemory(Photo photo)
    {
        if (photo.State != PhotoState.Loaded) return 0;

        // a display frame a cache pass prepared is held beside the decoded one
        return (long)photo.Width * photo.Height * photo.BytesPerPixel + photo.DisplayFrameBytes;
    }


    /// <summary>
    /// Estimates memory from metadata before the photo is fully loaded.
    /// </summary>
    private static long EstimatePhotoMemoryFromMetadata(Photo photo)
    {
        var (w, h) = photo.EstimatedDecodeSize;
        if (w == 0 || h == 0) return 8L * 1024 * 1024; // fallback estimate: 8 MB

        // an embedded preview is 8-bit whatever the sensor depth
        var isDeep = !photo.WillDecodeEmbeddedPreview && photo.Metadata.BitsPerChannel > 8;

        return (long)w * h * (isDeep ? 8 : 4);
    }


    /// <summary>
    /// Sums up the estimated memory of the current photo and all cached photos.
    /// </summary>
    private long EstimateCachedMemory(int centerIndex)
    {
        long total = 0;

        var current = Get(centerIndex);
        if (current is not null)
        {
            total += EstimatePhotoMemory(current);
        }

        lock (_cacheLock)
        {
            foreach (var idx in _cachedIndexes)
            {
                if (idx == centerIndex) continue;
                var photo = Get(idx);
                if (photo is not null)
                {
                    total += EstimatePhotoMemory(photo);
                }
            }
        }

        return total;
    }
}
