using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace HumankindArena.OverlayHud;

/// <summary>
/// Always-on-top interactive spectator console anchored to the top-left of the HUMANKIND
/// game window (Normal 3D & ZeroRender) or desktop work area (PureSandboxHeadless).
/// Click any Empire card or operation row to expand the right-hand Empire Inspector Drawer
/// (Empire State, Full Reasoning CoT, Command Failure Diagnostics, Memory/Telegrams, Raw I/O).
/// </summary>
public sealed partial class TopLeftOverlayForm : Form
{
    private const float LogicalLeftWidth = 584f;
    private const float LogicalInspectorWidth = 604f;
    private const float LogicalMiniWidth = 530f;
    private const float LogicalMiniHeight = 40f;
    private const int MarginOffset = 14;
    private const int MaxVisibleOps = 11;

    private const int HotkeyToggleClickThroughId = 9000;
    private const int HotkeyToggleMiniId = 9001;
    private const int HotkeyToggleVisibleId = 9002;
    private const int WmHotkey = 0x0312;

    private const uint ModNone = 0x0000;
    private const uint ModControl = 0x0002;
    private const uint VkF6 = 0x75;
    private const uint VkF7 = 0x76;
    private const uint VkF11 = 0x7A;

    private const int GwlExStyle = -20;
    private const int WsExTopmost = 0x00000008;
    private const int WsExTransparent = 0x00000020;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExLayered = 0x00080000;

    private static readonly IntPtr HwndTopmost = new(-1);
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpShowWindow = 0x0040;
    private const uint SwpFrameChanged = 0x0020;

    private static readonly Color[] EmpirePalette =
    {
        Color.FromArgb(77, 208, 225),   // E0 Cyan
        Color.FromArgb(255, 213, 79),   // E1 Gold
        Color.FromArgb(255, 138, 128),  // E2 Coral
        Color.FromArgb(129, 199, 132),  // E3 Emerald
        Color.FromArgb(206, 147, 216),  // E4 Purple
        Color.FromArgb(255, 183, 77),   // E5 Orange
    };

    private static readonly (InspectorTabKind Tab, string Label)[] InspectorTabs =
    {
        (InspectorTabKind.EmpireState, "Overview"),
        (InspectorTabKind.Reasoning, "Reasoning"),
        (InspectorTabKind.CommandDiagnostics, "Actions"),
        (InspectorTabKind.MemoryAndDiplomacy, "Notes & mail"),
        (InspectorTabKind.RawPromptAndResponse, "Raw I/O")
    };

    private readonly LiveArenaStateTracker _tracker;
    private readonly EmpireInspectorService _inspector;
    private readonly System.Windows.Forms.Timer? _repaintTimer;
    private readonly System.Windows.Forms.Timer? _anchorTimer;
    private readonly RichTextBox _detailBox;

    // UI interaction state
    private bool _miniCollapsed;
    private bool _overlayVisible = true;
    private bool _clickThrough;
    private bool _anchoredToGameWindow;
    private bool _userDraggedManually;
    private bool _isDragging;
    private Point _dragStartMouse;
    private Point _dragStartForm;
    private int _pulseTick;

    // Filter state for left operations stream
    private int? _opFilterEmpire;
    private bool _opFilterOnlyFailures;

    // Right-hand Inspector Drawer state
    private int? _selectedEmpireIndex;
    private int _inspectedTurn;
    private bool _followLatestTurn = true;
    private InspectorTabKind _activeTab = InspectorTabKind.EmpireState;
    private EmpireTurnInspectorBundle? _currentBundle;
    private string _lastBundleKey = string.Empty;
    private long _loadGeneration;
    private CancellationTokenSource? _bundleLoadCts;
    private string _statusToast = string.Empty;
    private DateTime _statusToastUntilUtc = DateTime.MinValue;

    // Clickable hit regions rebuilt on each paint
    private readonly List<HitRegion> _hitRegions = new();
    private string? _hoveredKey;

    // Let Windows substitute glyphs for localized game names and archived text.
    private const string UiFontFamily = "Segoe UI";

    // DPI-scaled GDI fonts
    private float _cachedFontScale = -1f;
    private Font? _titleFont;
    private Font? _subFont;
    private Font? _sectionFont;
    private Font? _empNameFont;
    private Font? _empMetaFont;
    private Font? _summaryFont;
    private Font? _opFont;
    private Font? _opMonoFont;
    private Font? _btnFont;
    private Font? _footerFont;
    private Font? _detailBoxFont;

    private readonly StringFormat _ellipsisFormat = new(StringFormatFlags.NoWrap)
    {
        Trimming = StringTrimming.EllipsisCharacter
    };

    private readonly StringFormat _rightAlignFormat = new(StringFormatFlags.NoWrap)
    {
        Alignment = StringAlignment.Far,
        Trimming = StringTrimming.EllipsisCharacter
    };

    private readonly StringFormat _centerFormat = new(StringFormatFlags.NoWrap)
    {
        Alignment = StringAlignment.Center,
        LineAlignment = StringAlignment.Center,
        Trimming = StringTrimming.EllipsisCharacter
    };

    public TopLeftOverlayForm(
        LiveArenaStateTracker tracker,
        bool startCompact,
        bool offscreenPreviewOnly = false,
        int? initialSelectEmpire = null,
        InspectorTabKind initialTab = InspectorTabKind.EmpireState)
    {
        _tracker = tracker;
        _inspector = new EmpireInspectorService(tracker);
        _miniCollapsed = startCompact;
        _selectedEmpireIndex = initialSelectEmpire;
        _activeTab = initialTab;

        FormBorderStyle = FormBorderStyle.None;
        ShowInTaskbar = false;
        TopMost = true;
        StartPosition = FormStartPosition.Manual;
        BackColor = Color.FromArgb(13, 19, 29);
        Opacity = 0.93;

        SetStyle(
            ControlStyles.AllPaintingInWmPaint |
            ControlStyles.UserPaint |
            ControlStyles.OptimizedDoubleBuffer |
            ControlStyles.ResizeRedraw,
            true);

        _detailBoxFont = new Font(UiFontFamily, 9.5f, FontStyle.Regular);
        _detailBox = new RichTextBox
        {
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            BackColor = Color.FromArgb(14, 21, 32),
            ForeColor = Color.FromArgb(224, 234, 246),
            ScrollBars = RichTextBoxScrollBars.Vertical,
            WordWrap = true,
            DetectUrls = false,
            HideSelection = false,
            Visible = false,
            Font = _detailBoxFont
        };
        Controls.Add(_detailBox);

        float scale = ScaleFactor;
        Size = new Size(S(LogicalLeftWidth, scale), S(580, scale));

        if (!offscreenPreviewOnly)
        {
            _repaintTimer = new System.Windows.Forms.Timer { Interval = 350 };
            _repaintTimer.Tick += (_, _) => OnUiTick();
            _repaintTimer.Start();

            _anchorTimer = new System.Windows.Forms.Timer { Interval = 650 };
            _anchorTimer.Tick += (_, _) => UpdateWindowAnchor();
            _anchorTimer.Start();

            UpdateDynamicBounds();
            UpdateWindowAnchor();
        }
    }

    private float ScaleFactor => Math.Max(1f, DeviceDpi / 96f);
    private static int S(float v, float scale) => (int)Math.Round(v * scale);
    private static float Sf(float v, float scale) => v * scale;

    protected override CreateParams CreateParams
    {
        get
        {
            CreateParams cp = base.CreateParams;
            cp.ExStyle |= WsExTopmost | WsExLayered | WsExToolWindow;
            return cp;
        }
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        RegisterHotKey(Handle, HotkeyToggleClickThroughId, ModNone, VkF6);
        RegisterHotKey(Handle, HotkeyToggleMiniId, ModNone, VkF7);
        RegisterHotKey(Handle, HotkeyToggleVisibleId, ModControl, VkF11);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        try
        {
            if (IsHandleCreated)
            {
                UnregisterHotKey(Handle, HotkeyToggleClickThroughId);
                UnregisterHotKey(Handle, HotkeyToggleMiniId);
                UnregisterHotKey(Handle, HotkeyToggleVisibleId);
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Overlay hotkey cleanup failed: {ex.GetType().Name}");
        }

        base.OnFormClosing(e);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _repaintTimer?.Stop();
            _anchorTimer?.Stop();
            _repaintTimer?.Dispose();
            _anchorTimer?.Dispose();
            CancelPendingBundleLoad();
            DisposeFonts();
            _detailBox.Dispose();
            _detailBoxFont?.Dispose();
            _detailBoxFont = null;
            _ellipsisFormat.Dispose();
            _rightAlignFormat.Dispose();
            _centerFormat.Dispose();
        }
        base.Dispose(disposing);
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == WmHotkey)
        {
            int id = m.WParam.ToInt32();
            if (id == HotkeyToggleClickThroughId)
            {
                ToggleClickThrough();
            }
            else if (id == HotkeyToggleMiniId)
            {
                ToggleMiniCollapsed();
            }
            else if (id == HotkeyToggleVisibleId)
            {
                _overlayVisible = !_overlayVisible;
                if (_overlayVisible)
                {
                    Show();
                    UpdateWindowAnchor();
                    Invalidate();
                }
                else
                {
                    Hide();
                }
            }
        }

        base.WndProc(ref m);
    }

    private void ToggleClickThrough()
    {
        _clickThrough = !_clickThrough;
        if (IsHandleCreated)
        {
            int ex = GetWindowLong(Handle, GwlExStyle);
            if (_clickThrough) ex |= WsExTransparent;
            else ex &= ~WsExTransparent;
            SetWindowLong(Handle, GwlExStyle, ex);
            SetWindowPos(Handle, HwndTopmost, 0, 0, 0, 0, SwpNoMove | SwpNoSize | SwpNoActivate | SwpFrameChanged);
        }
        Opacity = _clickThrough ? 0.84 : 0.93;
        ShowToast(_clickThrough ? "Click-through on. Press F6 to interact again." : "Click-through off. Controls are active.");
        Invalidate();
    }

    private void ToggleMiniCollapsed()
    {
        _miniCollapsed = !_miniCollapsed;
        if (!_overlayVisible)
        {
            _overlayVisible = true;
            Show();
        }
        UpdateDynamicBounds();
        Invalidate();
    }

    private void ShowToast(string text)
    {
        _statusToast = text;
        _statusToastUntilUtc = DateTime.UtcNow.AddSeconds(2.5);
    }

    private void OnUiTick()
    {
        _pulseTick = (_pulseTick + 1) % 8;
        if (!_overlayVisible) return;

        var snap = _tracker.GetSnapshot();
        if (_selectedEmpireIndex.HasValue && !_miniCollapsed)
        {
            EnsureInspectorBundleUpToDate(snap);
        }

        UpdateDynamicBounds();
        Invalidate();
    }

    private void SelectEmpire(int empireIndex, int? specificTurn = null, InspectorTabKind? specificTab = null)
    {
        _miniCollapsed = false;
        _selectedEmpireIndex = empireIndex;
        if (specificTab.HasValue)
            _activeTab = specificTab.Value;

        if (specificTurn.HasValue && specificTurn.Value > 0)
        {
            _inspectedTurn = specificTurn.Value;
            _followLatestTurn = false;
        }
        else
        {
            _followLatestTurn = true;
            int cur = _tracker.GetSnapshot().CurrentTurn;
            if (cur > 0) _inspectedTurn = cur;
        }

        _lastBundleKey = string.Empty;
        EnsureInspectorBundleUpToDate(_tracker.GetSnapshot());
        UpdateDynamicBounds();
        Invalidate();
    }

    private void CancelPendingBundleLoad()
    {
        var prev = Interlocked.Exchange(ref _bundleLoadCts, null);
        if (prev != null)
        {
            try { prev.Cancel(); } catch (ObjectDisposedException ex) { System.Diagnostics.Debug.WriteLine(ex.GetType().Name); }
            try { prev.Dispose(); } catch (ObjectDisposedException ex) { System.Diagnostics.Debug.WriteLine(ex.GetType().Name); }
        }
    }

    private void CloseInspector()
    {
        Interlocked.Increment(ref _loadGeneration);
        CancelPendingBundleLoad();
        _selectedEmpireIndex = null;
        _lastBundleKey = string.Empty;
        _detailBox.Visible = false;
        UpdateDynamicBounds();
        Invalidate();
    }

    private void NavigateTurn(int delta)
    {
        if (!_selectedEmpireIndex.HasValue) return;
        var turns = _tracker.GetEmpireAvailableTurns(_selectedEmpireIndex.Value);
        if (turns.Count == 0) return;

        int curTurn = _inspectedTurn > 0 ? _inspectedTurn : turns[^1];
        int idx = turns.FindIndex(t => t >= curTurn);
        if (idx < 0) idx = turns.Count - 1;

        int nextIdx = Math.Clamp(idx + delta, 0, turns.Count - 1);
        _inspectedTurn = turns[nextIdx];
        _followLatestTurn = nextIdx == turns.Count - 1 && _inspectedTurn == _tracker.GetSnapshot().CurrentTurn;
        _lastBundleKey = string.Empty;
        EnsureInspectorBundleUpToDate(_tracker.GetSnapshot());
        Invalidate();
    }

    private void EnsureInspectorBundleUpToDate(OverlaySnapshot snap)
    {
        if (!_selectedEmpireIndex.HasValue) return;

        int empIdx = _selectedEmpireIndex.Value;
        int targetTurn = _followLatestTurn || _inspectedTurn <= 0
            ? Math.Max(1, snap.CurrentTurn)
            : _inspectedTurn;

        if (_followLatestTurn && snap.CurrentTurn > 0)
            _inspectedTurn = snap.CurrentTurn;

        bool isLiveTurn = snap.CurrentTurn > 0 && targetTurn == snap.CurrentTurn;
        // Refresh every ~3s on live turn even if revision didn't tick, or immediately on revision/selection change
        long timeBucket = isLiveTurn ? (DateTime.UtcNow.Ticks / TimeSpan.FromSeconds(2.5).Ticks) : 0;
        string key = $"{empIdx}|{targetTurn}|{snap.DataRevision}|{timeBucket}";
        if (key == _lastBundleKey)
            return;

        _lastBundleKey = key;
        long gen = Interlocked.Increment(ref _loadGeneration);
        var nextCts = new CancellationTokenSource();
        var prevCts = Interlocked.Exchange(ref _bundleLoadCts, nextCts);
        if (prevCts != null)
        {
            try { prevCts.Cancel(); } catch (ObjectDisposedException ex) { System.Diagnostics.Debug.WriteLine(ex.GetType().Name); }
            try { prevCts.Dispose(); } catch (ObjectDisposedException ex) { System.Diagnostics.Debug.WriteLine(ex.GetType().Name); }
        }
        var loadCt = nextCts.Token;

        _ = Task.Run(async () =>
        {
            try
            {
                var bundle = await _inspector.LoadBundleAsync(empIdx, targetTurn, preferLiveBridge: isLiveTurn, loadCt).ConfigureAwait(false);
                if (loadCt.IsCancellationRequested || gen != Volatile.Read(ref _loadGeneration))
                    return;
                if (!IsDisposed && IsHandleCreated)
                {
                    BeginInvoke(() =>
                    {
                        if (IsDisposed || !ShouldApplyLoadedBundle(gen, empIdx, targetTurn))
                            return;
                        _currentBundle = bundle;
                        ApplyActiveTabText();
                        Invalidate();
                    });
                }
            }
            catch (Exception ex)
            {
                // Ignore transient errors
                System.Diagnostics.Debug.WriteLine($"Overlay bundle load failed: {ex.GetType().Name}");
            }
        });
    }

    internal bool ShouldApplyLoadedBundle(long generation, int empireIndex, int turn) =>
        EmpireInspectorService.ShouldApplyLoadedBundle(
            generation, Volatile.Read(ref _loadGeneration),
            _selectedEmpireIndex, _inspectedTurn, empireIndex, turn);

    private void ApplyActiveTabText()
    {
        if (_currentBundle == null) return;
        if (!_currentBundle.TabTexts.TryGetValue(_activeTab, out string? text))
            text = "(No data available)";

        if (!string.Equals(_detailBox.Text, text, StringComparison.Ordinal))
        {
            int selStart = _detailBox.SelectionStart;
            _detailBox.SuspendLayout();
            _detailBox.Text = text;
            _detailBox.SelectionStart = Math.Min(selStart, _detailBox.TextLength);
            _detailBox.ResumeLayout();
        }
    }
}
