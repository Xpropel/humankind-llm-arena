using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace HumankindArena.OverlayHud;

public sealed partial class TopLeftOverlayForm
{
    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);

        if (_isDragging)
        {
            Point cur = Control.MousePosition;
            int dx = cur.X - _dragStartMouse.X;
            int dy = cur.Y - _dragStartMouse.Y;
            Location = new Point(_dragStartForm.X + dx, _dragStartForm.Y + dy);
            return;
        }

        string? hitKey = null;
        for (int i = _hitRegions.Count - 1; i >= 0; i--)
        {
            if (_hitRegions[i].Bounds.Contains(e.Location))
            {
                hitKey = _hitRegions[i].Key;
                break;
            }
        }

        if (hitKey != _hoveredKey)
        {
            _hoveredKey = hitKey;
            Invalidate();
        }

        float dragBandH = Sf(_miniCollapsed ? LogicalMiniHeight : 32f, SurfaceScale(ScaleFactor, ClientSize.Width));
        Cursor = hitKey != null
            ? Cursors.Hand
            : (e.Y <= dragBandH ? Cursors.SizeAll : Cursors.Default);
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoveredKey != null)
        {
            _hoveredKey = null;
            Invalidate();
        }
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.Button != MouseButtons.Left) return;

        for (int i = _hitRegions.Count - 1; i >= 0; i--)
        {
            if (_hitRegions[i].Bounds.Contains(e.Location))
            {
                _hitRegions[i].OnClick();
                return;
            }
        }

        float dragBandH = Sf(_miniCollapsed ? LogicalMiniHeight : 34f, SurfaceScale(ScaleFactor, ClientSize.Width));
        if (e.Y <= dragBandH)
        {
            _isDragging = true;
            _userDraggedManually = true;
            _dragStartMouse = Control.MousePosition;
            _dragStartForm = Location;
        }
    }

    protected override void OnMouseUp(MouseEventArgs e)
    {
        base.OnMouseUp(e);
        _isDragging = false;
    }

    // Keep space for five tabs and the turn controls when DPI scaling would
    // otherwise leave only a sliver for the inspector on a narrow screen.
    private float SurfaceScale(float scale, int availableWidth)
    {
        float minimum = _miniCollapsed ? LogicalMiniWidth :
            LogicalLeftWidth + (_selectedEmpireIndex.HasValue ? 268f : 0f);
        return Math.Min(scale, Math.Max(0.75f, availableWidth / minimum));
    }

    public Size ComputeDesiredSize(OverlaySnapshot snap, float scale, int maxScreenW, int maxScreenH)
    {
        scale = SurfaceScale(scale, maxScreenW);
        if (_miniCollapsed)
        {
            return new Size(Math.Min(maxScreenW, S(LogicalMiniWidth, scale)), S(LogicalMiniHeight, scale));
        }

        bool inspectorOpen = _selectedEmpireIndex.HasValue;
        float logicalW = inspectorOpen ? (LogicalLeftWidth + LogicalInspectorWidth) : LogicalLeftWidth;
        int w = Math.Min(maxScreenW, S(logicalW, scale));

        int empCount = Math.Max(1, snap.Empires.Count);
        float leftHeaderH = 76f;
        float empSectionH = 26f + empCount * 46f + 6f;
        var ops = _tracker.GetFilteredOperations(MaxVisibleOps, _opFilterEmpire, _opFilterOnlyFailures);
        int opsCount = Math.Clamp(ops.Count, 1, MaxVisibleOps);
        float opsSectionH = 28f + opsCount * 23f + 8f;
        float footerH = 26f;

        float logicalH = leftHeaderH + empSectionH + opsSectionH + footerH;
        if (inspectorOpen)
        {
            logicalH = Math.Max(logicalH, 620f);
        }

        int h = Math.Min(maxScreenH, S(logicalH, scale));
        return new Size(w, h);
    }

    private void UpdateDynamicBounds()
    {
        float scale = ScaleFactor;
        var screenArea = Screen.FromControl(this)?.WorkingArea ?? Screen.PrimaryScreen!.WorkingArea;
        var desired = ComputeDesiredSize(_tracker.GetSnapshot(), scale, screenArea.Width - 20, screenArea.Height - 28);

        if (Width != desired.Width || Height != desired.Height)
        {
            Size = desired;
        }

        LayoutDetailTextBox(SurfaceScale(scale, ClientSize.Width));
    }

    private void LayoutDetailTextBox(float scale)
    {
        bool show = !_miniCollapsed && _selectedEmpireIndex.HasValue;
        if (!show)
        {
            if (_detailBox.Visible) _detailBox.Visible = false;
            return;
        }

        int leftW = S(LogicalLeftWidth, scale);
        int boxX = leftW + S(10f, scale);
        int boxY = S(106f, scale);
        int boxW = Math.Max(120, ClientSize.Width - boxX - S(10f, scale));
        int boxH = Math.Max(120, ClientSize.Height - boxY - S(30f, scale));

        var targetBounds = new Rectangle(boxX, boxY, boxW, boxH);
        if (_detailBox.Bounds != targetBounds)
            _detailBox.Bounds = targetBounds;

        float fontSizePx = Sf(11.6f, scale);
        if (_detailBoxFont == null || Math.Abs(_detailBox.Font.Size - fontSizePx) > 0.3f || _detailBox.Font.Unit != GraphicsUnit.Pixel)
        {
            var nextFont = new Font(UiFontFamily, fontSizePx, FontStyle.Regular, GraphicsUnit.Pixel);
            var oldFont = _detailBoxFont;
            _detailBoxFont = nextFont;
            _detailBox.Font = nextFont;
            oldFont?.Dispose();
        }

        if (!_detailBox.Visible)
            _detailBox.Visible = true;
    }

    private void UpdateWindowAnchor()
    {
        if (!_overlayVisible || !IsHandleCreated || _isDragging) return;

        if (_userDraggedManually)
        {
            SetWindowPos(Handle, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
            return;
        }

        float scale = ScaleFactor;
        int margin = S(MarginOffset, scale);
        int targetX = Screen.PrimaryScreen!.WorkingArea.Left + margin;
        int targetY = Screen.PrimaryScreen!.WorkingArea.Top + margin;
        bool anchoredGame = false;

        try
        {
            var procs = Process.GetProcessesByName("Humankind");
            foreach (var proc in procs)
            {
                try
                {
                    IntPtr hwnd = ResolveGameWindowHandle(proc);
                    if (hwnd != IntPtr.Zero)
                    {
                        var pt = new POINT { X = 0, Y = 0 };
                        if (ClientToScreen(hwnd, ref pt))
                        {
                            targetX = pt.X + margin;
                            targetY = pt.Y + margin;
                            anchoredGame = true;
                            break;
                        }
                    }
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Overlay anchor failed: {ex.GetType().Name}");
        }

        _anchoredToGameWindow = anchoredGame;

        var screenBounds = Screen.FromPoint(new Point(targetX, targetY)).WorkingArea;
        targetX = Math.Clamp(targetX, screenBounds.Left + 6, Math.Max(screenBounds.Left + 6, screenBounds.Right - Width - 6));
        targetY = Math.Clamp(targetY, screenBounds.Top + 6, Math.Max(screenBounds.Top + 6, screenBounds.Bottom - Height - 6));

        if (Left != targetX || Top != targetY)
        {
            SetWindowPos(Handle, HwndTopmost, targetX, targetY, 0, 0, SwpNoSize | SwpNoActivate | SwpShowWindow);
        }
        else
        {
            SetWindowPos(Handle, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate);
        }
    }


    private void EnsureFonts(float scale)
    {
        if (_titleFont != null && Math.Abs(_cachedFontScale - scale) < 0.01f)
            return;

        DisposeFonts();
        _cachedFontScale = scale;

        _titleFont = new Font(UiFontFamily, Sf(13.2f, scale), FontStyle.Bold, GraphicsUnit.Pixel);
        _subFont = new Font(UiFontFamily, Sf(10.8f, scale), FontStyle.Regular, GraphicsUnit.Pixel);
        _sectionFont = new Font(UiFontFamily, Sf(11.2f, scale), FontStyle.Bold, GraphicsUnit.Pixel);
        _empNameFont = new Font(UiFontFamily, Sf(11.8f, scale), FontStyle.Bold, GraphicsUnit.Pixel);
        _empMetaFont = new Font(UiFontFamily, Sf(10.5f, scale), FontStyle.Regular, GraphicsUnit.Pixel);
        _summaryFont = new Font(UiFontFamily, Sf(10.4f, scale), FontStyle.Regular, GraphicsUnit.Pixel);
        _opFont = new Font(UiFontFamily, Sf(10.8f, scale), FontStyle.Regular, GraphicsUnit.Pixel);
        _opMonoFont = new Font("Consolas", Sf(10.6f, scale), FontStyle.Bold, GraphicsUnit.Pixel);
        _btnFont = new Font(UiFontFamily, Sf(10.0f, scale), FontStyle.Bold, GraphicsUnit.Pixel);
        _footerFont = new Font(UiFontFamily, Sf(10.0f, scale), FontStyle.Regular, GraphicsUnit.Pixel);
    }

    private void DisposeFonts()
    {
        _titleFont?.Dispose(); _titleFont = null;
        _subFont?.Dispose(); _subFont = null;
        _sectionFont?.Dispose(); _sectionFont = null;
        _empNameFont?.Dispose(); _empNameFont = null;
        _empMetaFont?.Dispose(); _empMetaFont = null;
        _summaryFont?.Dispose(); _summaryFont = null;
        _opFont?.Dispose(); _opFont = null;
        _opMonoFont?.Dispose(); _opMonoFont = null;
        _btnFont?.Dispose(); _btnFont = null;
        _footerFont?.Dispose(); _footerFont = null;
    }

    private static IntPtr ResolveGameWindowHandle(Process proc)
    {
        IntPtr main = proc.MainWindowHandle;
        if (IsUsableGameWindow(main))
            return main;

        IntPtr found = IntPtr.Zero;
        long bestArea = 0;
        uint targetPid = (uint)proc.Id;

        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out uint pid);
            if (pid == targetPid && IsUsableGameWindow(h, out long area) && area > bestArea)
            {
                bestArea = area;
                found = h;
            }
            return true;
        }, IntPtr.Zero);

        return found;
    }

    private static bool IsUsableGameWindow(IntPtr hwnd) => IsUsableGameWindow(hwnd, out _);

    private static bool IsUsableGameWindow(IntPtr hwnd, out long area)
    {
        area = 0;
        if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd) || IsIconic(hwnd))
            return false;
        if (!GetClientRect(hwnd, out RECT rect))
            return false;
        int cw = rect.Right - rect.Left;
        int ch = rect.Bottom - rect.Top;
        if (cw < 320 || ch < 240)
            return false;
        area = (long)cw * ch;
        return true;
    }

    private static string FormatRenderMode(string raw) => raw.ToLowerInvariant() switch
    {
        "normal" => "3D",
        "zerorender" => "Rendering off",
        "puresandboxheadless" => "Headless",
        "offline" => "Offline",
        _ => raw
    };

    private static string FormatVisionMode(string raw, int? empIdx) => raw.ToLowerInvariant() switch
    {
        "omnivision" => "Full map",
        "empire" => empIdx.HasValue ? $"E{empIdx.Value} view" : "Empire unknown",
        "default" => "Default view",
        _ => raw
    };

    private static string FormatK(long value)
    {
        if (value >= 1_000_000) return $"{value / 1_000_000.0:F2}M";
        if (value >= 1_000) return $"{value / 1_000.0:F1}K";
        return value.ToString();
    }

    private sealed record HitRegion(RectangleF Bounds, string Key, Action OnClick);

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X, Y; }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool IsIconic(IntPtr hWnd);
    [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr hWnd, out RECT lpRect);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr hWnd, ref POINT lpPoint);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int x, int y, int cx, int cy, uint uFlags);
    [DllImport("user32.dll", SetLastError = true)] private static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll", SetLastError = true)] private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
