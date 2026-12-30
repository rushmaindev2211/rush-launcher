using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Web.WebView2.Core;

namespace Rush;

public partial class MainWindow : Window
{
    private const string AppHost = "rush.example";
    private const string CoverHost = "covers.example";

    public MainWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) => RoundCorners();
        Loaded += async (_, _) => await StartAsync();
    }

    private async Task StartAsync()
    {
        try
        {
            var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Storage.Folder, Bridge.WebFolder));
            await Web.EnsureCoreWebView2Async(environment);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            MessageBox.Show("Rush needs the Microsoft Edge WebView2 Runtime. Install it from microsoft.com/edge/webview2, then open Rush again.", "Rush");
            Close();
            return;
        }

        var core = Web.CoreWebView2;
        core.Settings.AreDefaultContextMenusEnabled = false;
        core.Settings.IsStatusBarEnabled = false;
        core.Settings.IsZoomControlEnabled = false;
        core.Settings.AreBrowserAcceleratorKeysEnabled = false;
        core.Settings.IsNonClientRegionSupportEnabled = true;

        core.SetVirtualHostNameToFolderMapping(AppHost, Path.Combine(AppContext.BaseDirectory, "ui"), CoreWebView2HostResourceAccessKind.DenyCors);
        core.SetVirtualHostNameToFolderMapping(CoverHost, Storage.CoversFolder, CoreWebView2HostResourceAccessKind.Allow);

        // The window only ever shows our own files; links open in the browser.
        core.NavigationStarting += (_, e) => e.Cancel = !IsOurPage(e.Uri);
        core.NewWindowRequested += (_, e) =>
        {
            e.Handled = true;
            OpenInBrowser(e.Uri);
        };

        // A game that stops because this window closes still sends its last message,
        // and by then there is no page left to show it.
        var closed = false;
        Closed += (_, _) => closed = true;
        var bridge = new Bridge(this, json => Dispatcher.InvokeAsync(() =>
        {
            if (!closed) core.PostWebMessageAsJson(json);
        }));
        core.WebMessageReceived += async (_, e) =>
        {
            if (IsOurPage(e.Source)) await bridge.HandleAsync(JsonDocument.Parse(e.WebMessageAsJson).RootElement);
        };

        // The trailer stops while the window is down in the taskbar, and the page gives back its memory.
        void SaveMemory() => core.MemoryUsageTargetLevel = WindowState == WindowState.Minimized
            ? CoreWebView2MemoryUsageTargetLevel.Low : CoreWebView2MemoryUsageTargetLevel.Normal;
        StateChanged += (_, _) =>
        {
            core.PostWebMessageAsJson($$"""{"event":"minimized","data":{{(WindowState == WindowState.Minimized ? "true" : "false")}}}""");
            SaveMemory();
        };
        SaveMemory();

        core.Navigate($"https://{AppHost}/index.html");
    }

    private static bool IsOurPage(string url) => url.StartsWith($"https://{AppHost}/", StringComparison.Ordinal);

    public static void OpenInBrowser(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            Process.Start(new ProcessStartInfo(uri!.AbsoluteUri) { UseShellExecute = true });
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint window, int attribute, in int value, int size);

    private void RoundCorners()
    {
        const int cornerPreference = 33, round = 2;
        DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, cornerPreference, round, sizeof(int));
    }
}
