using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using Nodify;

namespace KovanTerm.Views;

/// <summary>
/// Repeatable smoothness measurement without mouse input. Enabled with the
/// <c>KOVAN_PERF_SELFTEST=&lt;log file&gt;</c> environment variable: after the terminals start it zooms and pans
/// programmatically, writes frame intervals and snapshot mode timings to the file, then closes the window.
/// </summary>
internal sealed class PerfSelfTest
{
    // One step per rendered frame: frame intervals reflect the real rendering cost
    private const int Steps = 60;

    private readonly Window _window;
    private readonly NodifyEditor _editor;
    private readonly string _logPath;
    private readonly List<double> _frameGapsMs = [];
    private TimeSpan _lastFrame;
    private readonly StringBuilder _log = new();

    public static void AttachIfRequested(Window window, NodifyEditor editor, TerminalCanvasController canvas)
    {
        if (Environment.GetEnvironmentVariable("KOVAN_PERF_SELFTEST") is not { Length: > 0 } logPath) return;
        var test = new PerfSelfTest(window, editor, logPath);
        canvas.Timing += test.OnTiming;
        window.Loaded += async (_, _) => await test.RunAsync();
    }

    private PerfSelfTest(Window window, NodifyEditor editor, string logPath)
    {
        _window = window;
        _editor = editor;
        _logPath = logPath;
    }

    private void OnTiming(string name, TimeSpan duration) =>
        _log.AppendLine($"{name}: {duration.TotalMilliseconds:F1} ms");

    private async Task RunAsync()
    {
        // Wait for the terminals to start and render their first output
        await Task.Delay(8000);

        await MeasureAsync("zoom 1.0 → 0.5 → 1.0", i => _editor.ViewportZoom = 1.0 - 0.5 * Math.Sin(Math.PI * i / Steps));

        var start = _editor.ViewportLocation;
        await MeasureAsync("pan 600 units right and back", i => _editor.ViewportLocation = start + new Vector(600 * Math.Sin(Math.PI * i / Steps), 0));

        // Two moves back to back: if the second starts before the cache refreshes, snapshots are captured on the spot
        await MeasureAsync("zoom again right after", i => _editor.ViewportZoom = 1.0 - 0.3 * Math.Sin(Math.PI * i / Steps), settleMs: 2000);

        // Ends at a zoom where the font size isn't whole: the canvas eases to the nearest one that is (#34)
        await MeasureAsync("zoom 1.0 → 0.83, then snap", i => _editor.ViewportZoom = 1.0 - 0.17 * i / Steps, settleMs: 1000);
        _log.AppendLine($"zoom after settling: {_editor.ViewportZoom:F4}");

        _log.Insert(0, $"Kovan Term smoothness self-test {DateTime.Now:yyyy-MM-dd HH:mm:ss}{Environment.NewLine}");
        File.WriteAllText(_logPath, _log.ToString());
        _window.Close();
    }

    private async Task MeasureAsync(string name, Action<int> step, int settleMs = 400)
    {
        _log.AppendLine().AppendLine($"== {name}");
        _frameGapsMs.Clear();
        _lastFrame = TimeSpan.Zero;
        var done = new TaskCompletionSource();
        var i = 0;
        // GC counters around the step: tells a garbage collection apart from other stalls when a frame is slow (#170)
        int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
        var gcPause = GC.GetTotalPauseDuration();
        EventHandler onFrame = (_, e) =>
        {
            // RenderingTime can fire more than once for the same frame
            if (e is not RenderingEventArgs r || r.RenderingTime == _lastFrame) return;
            if (_lastFrame != TimeSpan.Zero) _frameGapsMs.Add((r.RenderingTime - _lastFrame).TotalMilliseconds);
            _lastFrame = r.RenderingTime;
            if (i > Steps) { done.TrySetResult(); return; }
            step(i++);
        };
        CompositionTarget.Rendering += onFrame;
        await done.Task;
        CompositionTarget.Rendering -= onFrame;
        var sorted = _frameGapsMs.Order().ToList();
        if (sorted.Count > 0)
            _log.AppendLine($"frames: {sorted.Count} | avg {sorted.Average():F1} ms (~{1000 / sorted.Average():F0} fps) | p95 {sorted[(int)(sorted.Count * 0.95)]:F1} ms | worst {sorted[^1]:F1} ms | over 33 ms {sorted.Count(g => g > 33)}");
        _log.AppendLine($"gc: gen0 {GC.CollectionCount(0) - gen0}, gen1 {GC.CollectionCount(1) - gen1}, gen2 {GC.CollectionCount(2) - gen2}, paused {(GC.GetTotalPauseDuration() - gcPause).TotalMilliseconds:F1} ms");
        var slow = _frameGapsMs.Select((gap, frame) => (gap, frame)).Where(f => f.gap > 100).ToList();
        if (slow.Count > 0)
            _log.AppendLine("slow frames: " + string.Join(", ", slow.Select(f => $"#{f.frame} {f.gap:F0} ms")));
        // Wait for things to settle so leaving snapshot mode is measured too
        await Task.Delay(settleMs);
    }

}
