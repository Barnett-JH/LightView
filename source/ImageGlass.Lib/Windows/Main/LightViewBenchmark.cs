// LightView 2026-12-29. GPLv3. Only present in benchmark builds.
#if LIGHTVIEW_BENCH
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using ImageGlass.Common.ServiceProviders;
using ImageGlass.Common.Photoing;
using ImageGlass.Common.Types;
using Avalonia.Input;

namespace ImageGlass.Common.Windows;

public partial class MainWindowView
{
    private async Task RunBenchmarkAsync()
    {
        using var process = Process.GetCurrentProcess();
        var path = Path.Combine(AppContext.BaseDirectory, "bench");
        if (!Directory.Exists(path)) return;
        var log = Path.Combine(path, "result.txt");
        void Record(string key, double value) =>
            File.AppendAllText(log, FormattableString.Invariant($"{key} {value:F1}\n"));
        void Memory(string phase)
        {
            process.Refresh();
            Record(phase + "_private_MiB", process.PrivateMemorySize64 / 1048576d);
            Record(phase + "_working_MiB", process.WorkingSet64 / 1048576d);
            Record(phase + "_peak_MiB", process.PeakWorkingSet64 / 1048576d);
            Record(phase + "_cache_MiB", Core.Photos.CachedMemoryMb);
        }
        async Task WaitImage(int index)
        {
            var timer=Stopwatch.StartNew();
            while (timer.ElapsedMilliseconds < 6000)
            {
                var p=PART_Viewer.Photo;
                if (p?.State == PhotoState.Loaded && p.Error==null &&
                    Path.GetFileName(p.FilePath)==$"{index:D3}.jpg" && p.Width==3840 &&
                    PART_Viewer._firstDrawTcs?.Task.IsCompletedSuccessfully==true &&
                    Core.Photos.CurrentIndex==index) return;
                await Task.Delay(2);
            }
            throw new Exception($"Target {index} did not draw. Current {Core.Photos.CurrentIndex} {PART_Viewer.Photo?.State} {PART_Viewer.Photo?.Error}");
        }
        try
        {
            var startup=(DateTime.UtcNow-process.StartTime.ToUniversalTime()).TotalMilliseconds;
            File.WriteAllText(log, Core.BuildInfo.FullVersion+"\n");
            Record("main_loaded_ms",startup);
            await Task.Delay(650);
            Memory("idle");
            var timer=Stopwatch.StartNew();
            await Core.API.RunApiAsync(API.IG_OpenPath,Path.Combine(path,"photos"));
            await WaitImage(0);
            Record("first_ms",timer.Elapsed.TotalMilliseconds);
            await Task.Delay(2500);
            Memory("still");
            timer.Restart();
            for (var i=1; i<=12; ++i)
            {
                await Core.API.RunApiAsync(API.IG_ViewNext);
                await WaitImage(i);
            }
            Record("twelve_draws_ms",timer.Elapsed.TotalMilliseconds);
            await Task.Delay(700);
            timer.Restart();
            for (var i=0; i<14; ++i) await Core.API.RunApiAsync(API.IG_ViewNext);
            await WaitImage(26);
            Record("burst14_ms",timer.Elapsed.TotalMilliseconds);
            await Task.Delay(600);
            var right=new KeyEventArgs { Key=Key.Right };
            for (var i=0;i<10;i++)
            {
                await Core.API.HandleKeyDownAsync(right);
                await Task.Delay(32);
            }
            timer.Restart();
            await Core.API.HandleKeyUpAsync(right);
            await WaitImage(4);
            Record("keyup_ms",timer.Elapsed.TotalMilliseconds);
            await Task.Delay(1600);
            Memory("end");
            if (Core.Photos.CurrentIndex!=4 || PART_Viewer.Photo?.Width!=3840) throw new Exception("Lost target");
            // Isolate file-list allocations from JPEG, GPU and window allocations.
            var names = new string[10000];
            for (int i = 0; i < names.Length; i++) names[i] = Path.Combine(path, $"entry-{i:D5}.jpg");
            using (var list = new PhotoManager())
            {
                var allocated = GC.GetAllocatedBytesForCurrentThread();
                timer.Restart();
                list.Add(names);
                var elapsed = timer.Elapsed.TotalMilliseconds;
                Record("list10k_alloc_MiB", (GC.GetAllocatedBytesForCurrentThread()-allocated) / 1048576d);
                Record("list10k_build_ms", elapsed);
                if (list.Count != names.Length) throw new Exception("Missing list items");
            }
            // Reuse the same fixture across tabs. Each tab has its own file target.
            for (int i = 1; i < 8; i++)
            {
                NewTab(Path.Combine(path, "photos", $"{i+4:D3}.jpg"));
                await WaitImage(i+4);
            }
            await Task.Delay(1600);
            Memory("tabs8");
            timer.Restart();
            for (int i = 0; i < 8; i++)
            {
                Activate(_tabs[i]);
                await WaitImage(i+4);
            }
            Record("tab_switch_avg_ms", timer.Elapsed.TotalMilliseconds / 8);
            if (_tabs.Count != 8 || Core.Photos.Count != 32) throw new Exception("Tab state lost");
            File.AppendAllText(log,"DONE\n");
        }
        catch(Exception ex) { File.AppendAllText(log,ex.ToString()); }
        finally { App.MainWindow.Close(); }
    }
}
#endif
