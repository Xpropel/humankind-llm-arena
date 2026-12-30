using System.Drawing.Imaging;

namespace HumankindArena.OverlayHud;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\HumankindArena_OverlayHud_SingleInstance";

    internal static string ResolveRunsDirectory(string? cliRunsDir = null)
    {
        if (!string.IsNullOrWhiteSpace(cliRunsDir))
            return cliRunsDir.Trim();
        string? envRuns = Environment.GetEnvironmentVariable("HK_ARENA_RUNS_DIR");
        return !string.IsNullOrWhiteSpace(envRuns)
            ? envRuns.Trim()
            : Path.GetFullPath(Path.Combine(Directory.GetCurrentDirectory(), "runs"));
    }

    [STAThread]
    private static void Main(string[] args)
    {
        string? envBridge = Environment.GetEnvironmentVariable("HK_ARENA_BRIDGE_URL");
        string bridgeUrl = !string.IsNullOrWhiteSpace(envBridge) ? envBridge.Trim() : "http://127.0.0.1:18765";
        string runsDir = ResolveRunsDirectory();
        bool startCompact = false;
        string? renderPreviewPath = null;
        int? selectEmpire = null;
        InspectorTabKind selectTab = InspectorTabKind.EmpireState;

        for (int i = 0; i < args.Length; i++)
        {
            string arg = args[i];
            if (arg.Equals("--bridge-url", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                bridgeUrl = args[++i];
            }
            else if (arg.Equals("--runs-dir", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                runsDir = args[++i];
            }
            else if (arg.Equals("--compact", StringComparison.OrdinalIgnoreCase))
            {
                startCompact = true;
            }
            else if (arg.Equals("--render-preview", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                renderPreviewPath = args[++i];
            }
            else if (arg.Equals("--select-empire", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length && int.TryParse(args[++i], out int empIdx))
            {
                selectEmpire = empIdx;
            }
            else if (arg.Equals("--select-tab", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length && int.TryParse(args[++i], out int tabIdx))
            {
                if (Enum.IsDefined(typeof(InspectorTabKind), tabIdx))
                    selectTab = (InspectorTabKind)tabIdx;
            }
        }

        if (!string.IsNullOrWhiteSpace(renderPreviewPath))
        {
            using var previewTracker = new LiveArenaStateTracker(bridgeUrl, runsDir);
            Thread.Sleep(2000);
            using var previewForm = new TopLeftOverlayForm(previewTracker, startCompact, offscreenPreviewOnly: true, initialSelectEmpire: selectEmpire, initialTab: selectTab);
            using var bmp = previewForm.RenderPreviewBitmap(scale: 1.25f);
            string? dir = Path.GetDirectoryName(renderPreviewPath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            bmp.Save(renderPreviewPath, ImageFormat.Png);
            return;
        }

        using var mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool createdNew);
        if (!createdNew)
        {
            return;
        }

        ApplicationConfiguration.Initialize();

        using var tracker = new LiveArenaStateTracker(bridgeUrl, runsDir);
        using var form = new TopLeftOverlayForm(tracker, startCompact, offscreenPreviewOnly: false, initialSelectEmpire: selectEmpire, initialTab: selectTab);
        Application.Run(form);
    }
}
