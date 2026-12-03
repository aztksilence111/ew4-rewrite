#if EW4_PERFORMANCE_DIAGNOSTICS
using Android.App;
using Android.Content;
using Android.OS;
using Android.Webkit;
using Java.Interop;
using System.Text;
using System.Text.Json;

namespace Ew4.Android;

public sealed partial class MainActivity
{
    private const int PerformanceExportRequest = 444;
    private const int MaxReportLength = 12_000_000;
    private readonly object performanceGate = new();
    private PerformanceSession? performanceSession;
    private string? performanceExport;
    private readonly long diagnosticActivityStarted = SystemClock.ElapsedRealtime();
    private readonly List<object> diagnosticStartupStages = [];
    private string? diagnosticStartupStage;
    private long? diagnosticStartupReadyMs;

    private void RecordDiagnosticStartup(string stage, bool complete)
    {
        int progress = stage.IndexOf('（');
        if (progress >= 0) stage = stage[..progress];
        lock (performanceGate)
        {
            if (stage != diagnosticStartupStage && diagnosticStartupStages.Count < 128)
                diagnosticStartupStages.Add(new { stage, elapsedMs = SystemClock.ElapsedRealtime() - diagnosticActivityStarted });
            diagnosticStartupStage = stage;
            if (complete) diagnosticStartupReadyMs = SystemClock.ElapsedRealtime() - diagnosticActivityStarted;
        }
    }

    private sealed record DeviceSample(long ElapsedMs, long ProcessCpuMs, int? ProcessPssKiB, int? ThermalStatus,
        double? BatteryTemperatureC, int? BatteryPercent, int? Plugged);

    private static string? HardwareText(string path)
    {
        try { return File.ReadAllText(path).Trim(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    private object MemoryConfiguration()
    {
        using var manager = GetSystemService(ActivityService) as ActivityManager;
        using var memory = new ActivityManager.MemoryInfo();
        manager?.GetMemoryInfo(memory);
        return new { totalRamBytes = manager == null ? (long?)null : memory.TotalMem,
            availableRamBytes = manager == null ? (long?)null : memory.AvailMem,
            heapClassMiB = manager?.MemoryClass, largeHeapClassMiB = manager?.LargeMemoryClass,
            lowRamDevice = manager?.IsLowRamDevice };
    }

    private sealed class PerformanceSession
    {
        public long Started { get; } = SystemClock.ElapsedRealtime();
        public CancellationTokenSource Cancellation { get; } = new();
        public List<DeviceSample> Samples { get; } = [];
    }

    private DeviceSample SampleDevice(long started, bool includeMemory)
    {
        using var power = GetSystemService(PowerService) as PowerManager;
        int? pss = null;
        if (includeMemory)
        {
            using var memory = new global::Android.OS.Debug.MemoryInfo();
            global::Android.OS.Debug.GetMemoryInfo(memory);
            pss = memory.TotalPss;
        }
        using var battery = RegisterReceiver(null, new IntentFilter(Intent.ActionBatteryChanged));
        int temperature = battery?.GetIntExtra("temperature", int.MinValue) ?? int.MinValue;
        int level = battery?.GetIntExtra("level", -1) ?? -1, scale = battery?.GetIntExtra("scale", -1) ?? -1;
        return new(SystemClock.ElapsedRealtime() - started, global::Android.OS.Process.ElapsedCpuTime,
            pss,
            OperatingSystem.IsAndroidVersionAtLeast(29) && power != null ? (int)power.CurrentThermalStatus : null,
            temperature == int.MinValue ? null : temperature / 10d,
            level >= 0 && scale > 0 ? level * 100 / scale : null, battery?.GetIntExtra("plugged", 0));
    }

    private string StartPerformanceSession()
    {
        StopPerformanceSession();
        var session = new PerformanceSession();
        var cancellation = session.Cancellation.Token;
        lock (performanceGate)
        {
            session.Samples.Add(SampleDevice(session.Started, true));
            performanceSession = session;
        }
        _ = Task.Run(async () =>
        {
            try
            {
                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
                for (int count = 0; count < 120 && await timer.WaitForNextTickAsync(cancellation); count++)
                {
                    var sample = SampleDevice(session.Started, false);
                    lock (performanceGate)
                        if (ReferenceEquals(performanceSession, session)) session.Samples.Add(sample);
                }
            }
            catch (System.OperationCanceledException) { }
        });
        using var webViewPackage = WebView.CurrentWebViewPackage;
        using var package = PackageManager!.GetPackageInfo(PackageName!, 0);
        using var display = WindowManager?.DefaultDisplay;
        var metrics = Resources?.DisplayMetrics;
        return JsonSerializer.Serialize(new
        {
            model = Build.Model, android = Build.VERSION.Release, sdk = (int)Build.VERSION.SdkInt,
            webView = webViewPackage?.VersionName, refreshHz = display?.RefreshRate,
            version = package?.VersionName, applicationId = PackageName,
            manufacturer = Build.Manufacturer, brand = Build.Brand, device = Build.Device,
            hardware = Build.Hardware, board = Build.Board,
            socManufacturer = OperatingSystem.IsAndroidVersionAtLeast(31) ? Build.SocManufacturer : null,
            socModel = OperatingSystem.IsAndroidVersionAtLeast(31) ? Build.SocModel : null,
            abis = Build.SupportedAbis, cores = System.Environment.ProcessorCount,
            cpuPresent = HardwareText("/sys/devices/system/cpu/present"), cpuOnline = HardwareText("/sys/devices/system/cpu/online"),
            cpuMaxFrequencyKHz = Enumerable.Range(0, Math.Min(64, System.Environment.ProcessorCount))
                .Select(core => new { core, value = HardwareText($"/sys/devices/system/cpu/cpu{core}/cpufreq/cpuinfo_max_freq") }).ToArray(),
            memory = MemoryConfiguration(),
            startup = new { readyElapsedMs = diagnosticStartupReadyMs, stages = diagnosticStartupStages.ToArray(),
                scope = "This activity instance to frontend ready; excludes OS time before activity construction" },
            screen = new { widthPixels = metrics?.WidthPixels, heightPixels = metrics?.HeightPixels,
                density = metrics?.Density, densityDpi = metrics == null ? (int?)null : (int)metrics.DensityDpi,
                fontScale = Resources?.Configuration?.FontScale,
                supportedModes = display?.GetSupportedModes()?.Select(mode => new { width = mode.PhysicalWidth,
                    height = mode.PhysicalHeight, refreshHz = mode.RefreshRate }).ToArray() },
            unavailableFields = "null or null frequency values mean the OS did not expose that field; RAM and battery temperature do not measure GPU memory or SoC temperature"
        });
    }

    private DeviceSample[] StopPerformanceSession(bool sampleEnd = false)
    {
        lock (performanceGate)
        {
            if (performanceSession is not { } session) return [];
            performanceSession = null;
            session.Cancellation.Cancel();
            session.Cancellation.Dispose();
            if (sampleEnd) session.Samples.Add(SampleDevice(session.Started, true));
            return [.. session.Samples];
        }
    }

    private void PickPerformanceExport(string report) => RunOnUiThread(() =>
    {
        if (IsFinishing || performanceExport != null) return;
        if (report.Length > MaxReportLength) { PerformanceExportStatus("报告过大，请缩短采样时间"); return; }
        performanceExport = report;
        try
        {
            using var intent = new Intent(Intent.ActionCreateDocument);
            intent.AddCategory(Intent.CategoryOpenable);
            intent.SetType("application/json");
            intent.PutExtra(Intent.ExtraTitle, "ew4-r-performance-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json");
            StartActivityForResult(intent, PerformanceExportRequest);
        }
        catch (Java.Lang.Exception)
        {
            performanceExport = null;
            PerformanceExportStatus("无法打开保存窗口，可重新导出");
        }
    });

    private void CompletePerformanceExport(global::Android.Net.Uri? target)
    {
        string? report = performanceExport;
        if (target == null || report == null)
        {
            performanceExport = null;
            PerformanceExportStatus("已取消保存");
            return;
        }
        _ = Task.Run(() =>
        {
            string message;
            try
            {
                using (var output = ContentResolver!.OpenOutputStream(target, "wt") ?? throw new IOException())
                using (var writer = new StreamWriter(output, new UTF8Encoding(false))) writer.Write(report);
                message = "报告已保存";
            }
            catch (Exception error) when (error is IOException or Java.Lang.Exception or UnauthorizedAccessException)
            {
                message = "报告保存失败，可重新导出";
            }
            RunOnUiThread(() =>
            {
                performanceExport = null;
                PerformanceExportStatus(message);
            });
        });
    }

    private void PerformanceExportStatus(string message) =>
        web?.EvaluateJavascript("window.ew4PerformanceExportStatus(" + JsonSerializer.Serialize(message) + ")", null);

    private sealed class PerformanceBridge(MainActivity activity) : Java.Lang.Object
    {
        [JavascriptInterface, Export("start")]
        public string Start() => activity.StartPerformanceSession();

        [JavascriptInterface, Export("stop")]
        public string Stop() => JsonSerializer.Serialize(activity.StopPerformanceSession(true), new JsonSerializerOptions(JsonSerializerDefaults.Web));

        [JavascriptInterface, Export("save")]
        public void Save(string report) => activity.PickPerformanceExport(report);
    }
}
#endif
