using System.Text;
using System.Text.Json;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Webkit;
using Java.Interop;

[assembly: UsesPermission(Android.Manifest.Permission.Internet)]

namespace MovementLab;

[Activity(MainLauncher = true, Exported = true, Label = "移动性能测试",
    ConfigurationChanges = Android.Content.PM.ConfigChanges.Orientation | Android.Content.PM.ConfigChanges.ScreenSize)]
public sealed class MainActivity : Activity
{
    private const int ExportRequest = 42;
    private readonly MovementFixture fixture = new();
    private WebView? web;
    private string? export;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        using var stream = Assets!.Open("index.html");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        web = new(this);
        web.Settings.JavaScriptEnabled = true;
        web.Settings.AllowFileAccess = false;
        web.Settings.AllowContentAccess = false;
        web.SetWebViewClient(new LocalClient(fixture, reader.ReadToEnd(), DeviceInfo()));
        web.AddJavascriptInterface(new ExportBridge(this), "MovementReport");
        SetContentView(web);
        web.LoadUrl("https://movement.lab/");
    }

    private string DeviceInfo()
    {
        using var package = WebView.CurrentWebViewPackage;
        var refreshHz = OperatingSystem.IsAndroidVersionAtLeast(30) ? Display?.RefreshRate : null;
        return JsonSerializer.Serialize(new { model = Build.Model, android = Build.VERSION.Release,
            webview = package?.VersionName, refreshHz, version = "0.1.0" });
    }

    private void SaveReport(string report) => RunOnUiThread(() =>
    {
        if (export != null || report.Length > 500_000) return;
        export = report;
        using var intent = new Intent(Intent.ActionCreateDocument);
        intent.AddCategory(Intent.CategoryOpenable);
        intent.SetType("application/json");
        intent.PutExtra(Intent.ExtraTitle, "movement-lab-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".json");
        StartActivityForResult(intent, ExportRequest);
    });

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode != ExportRequest) return;
        string? report = export;
        export = null;
        if (resultCode != Result.Ok || data?.Data == null || report == null) return;
        string message;
        try
        {
            using var output = ContentResolver!.OpenOutputStream(data.Data, "wt") ?? throw new IOException();
            using var writer = new StreamWriter(output, new UTF8Encoding(false));
            writer.Write(report);
            message = "报告已保存";
        }
        catch (Exception error) when (error is IOException or Java.Lang.Exception or UnauthorizedAccessException)
        {
            message = "报告保存失败，可重新导出";
        }
        web?.EvaluateJavascript("window.exportStatus(" + JsonSerializer.Serialize(message) + ")", null);
    }

    private sealed class ExportBridge(MainActivity host) : Java.Lang.Object
    {
        [JavascriptInterface, Export("save")]
        public void Save(string report) => host.SaveReport(report);
    }

    private sealed class LocalClient(MovementFixture fixture, string page, string deviceInfo) : WebViewClient
    {
        private readonly object gate = new();

        public override bool ShouldOverrideUrlLoading(WebView? view, IWebResourceRequest? request) => true;

        public override WebResourceResponse ShouldInterceptRequest(WebView? view, IWebResourceRequest? request)
        {
            var uri = request?.Url;
            if (uri?.Scheme != "https" || uri.Host != "movement.lab")
                return Response("text/plain", "", 404);
            if (uri.Path == "/") return Response("text/html", page);
            if (uri.Path == "/device") return Response("application/json", deviceInfo);
            if (uri.Path != "/action") return Response("text/plain", "", 404);
            int destination = int.TryParse(uri.GetQueryParameter("cell"), out int cell) ? cell : -1;
            lock (gate)
                return Response("application/json", fixture.Dispatch(uri.GetQueryParameter("op") ?? "", destination,
                    uri.GetQueryParameter("large") == "true", uri.GetQueryParameter("reuse") == "true"));
        }

        private static WebResourceResponse Response(string mime, string body, int status = 200) =>
            new(mime, "UTF-8", status, status == 200 ? "OK" : "Not found",
                new Dictionary<string, string> { ["Cache-Control"] = "no-store" },
                new MemoryStream(Encoding.UTF8.GetBytes(body)));
    }
}
