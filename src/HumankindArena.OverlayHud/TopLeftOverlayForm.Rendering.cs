using System.Diagnostics;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace HumankindArena.OverlayHud;

public sealed partial class TopLeftOverlayForm
{
    public Bitmap RenderPreviewBitmap(float scale = 1.25f)
    {
        var snap = _tracker.GetSnapshot();
        if (_selectedEmpireIndex.HasValue)
        {
            int targetTurn = Math.Max(1, snap.CurrentTurn);
            _inspectedTurn = targetTurn;
            _currentBundle = _inspector.LoadBundleAsync(_selectedEmpireIndex.Value, targetTurn, preferLiveBridge: true)
                .GetAwaiter().GetResult();
        }

        var sz = ComputeDesiredSize(snap, scale, 2200, 1400);
        var bmp = new Bitmap(sz.Width, sz.Height);
        using (var g = Graphics.FromImage(bmp))
        {
            RenderSurface(g, snap, sz.Width, sz.Height, scale, drawInspectorTextDirectly: true);
        }
        return bmp;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        RenderSurface(e.Graphics, _tracker.GetSnapshot(), ClientSize.Width, ClientSize.Height, ScaleFactor, drawInspectorTextDirectly: false);
    }

    private void RenderSurface(Graphics g, OverlaySnapshot snap, int w, int h, float scale, bool drawInspectorTextDirectly)
    {
        EnsureFonts(scale);
        _hitRegions.Clear();

        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.ClearTypeGridFit;

        using var bgBrush = new SolidBrush(Color.FromArgb(13, 19, 29));
        g.FillRectangle(bgBrush, 0, 0, w, h);

        using var borderPen = new Pen(Color.FromArgb(56, 128, 184), Math.Max(1f, Sf(1.5f, scale)));
        g.DrawRectangle(borderPen, 0.5f, 0.5f, w - 1.5f, h - 1.5f);

        if (_miniCollapsed)
        {
            DrawMiniBar(g, snap, w, h, scale);
            return;
        }

        bool inspectorOpen = _selectedEmpireIndex.HasValue;
        int leftW = inspectorOpen ? S(LogicalLeftWidth, scale) : w;

        DrawLeftDashboard(g, snap, leftW, h, scale);

        if (inspectorOpen)
        {
            using var splitPen = new Pen(Color.FromArgb(46, 94, 136), Math.Max(1f, Sf(1.2f, scale)));
            g.DrawLine(splitPen, leftW, 1f, leftW, h - 2f);
            DrawRightInspectorChrome(g, snap, leftW, w - leftW, h, scale, drawInspectorTextDirectly);
        }

        // Bottom footer across full panel width
        DrawFooterBar(g, snap, w, h, scale);
    }

    private void DrawMiniBar(Graphics g, OverlaySnapshot snap, int w, int h, float scale)
    {
        Color accent = snap.BridgeConnected ? Color.FromArgb(56, 214, 162) : Color.FromArgb(239, 108, 108);
        using var accentBrush = new SolidBrush(accent);
        g.FillRectangle(accentBrush, 1f, 1f, Sf(4f, scale), h - 2f);

        using var titleBrush = new SolidBrush(Color.FromArgb(238, 246, 255));
        string turnStr = snap.CurrentTurn > 0 ? $"T{snap.CurrentTurn}/{snap.MaxTurns}" : "等待";
        g.DrawString($"● LLM竞技场 {turnStr}", _empNameFont!, titleBrush, new RectangleF(Sf(12f, scale), Sf(11f, scale), Sf(155f, scale), Sf(18f, scale)), _ellipsisFormat);

        float chipX = Sf(168f, scale);
        foreach (var emp in snap.Empires)
        {
            Color c = EmpirePalette[Math.Abs(emp.EmpireIndex) % EmpirePalette.Length];
            string st = emp.Phase switch
            {
                EmpireLivePhase.Ready => "✓",
                EmpireLivePhase.Thinking => "思",
                EmpireLivePhase.Executing => "▶",
                _ => "·"
            };
            var rect = new RectangleF(chipX, Sf(8f, scale), Sf(54f, scale), Sf(24f, scale));
            int capturedIdx = emp.EmpireIndex;
            DrawPillButton(g, rect, $"mini-emp-{capturedIdx}", $"E{capturedIdx} {st}", c, false, () => SelectEmpire(capturedIdx));
            chipX += Sf(58f, scale);
        }

        DrawPillButton(g, new RectangleF(w - Sf(96f, scale), Sf(8f, scale), Sf(86f, scale), Sf(24f, scale)),
            "mini-expand", "展开面板 F7", Color.FromArgb(144, 202, 249), false, ToggleMiniCollapsed);
    }

    private void DrawLeftDashboard(Graphics g, OverlaySnapshot snap, int leftW, int h, float scale)
    {
        // Header Panel
        float headerH = Sf(74f, scale);
        using var headerBg = new SolidBrush(Color.FromArgb(19, 30, 46));
        g.FillRectangle(headerBg, 1f, 1f, leftW - 2f, headerH);

        Color accentColor = snap.BridgeConnected
            ? (snap.IsInGame ? Color.FromArgb(56, 214, 162) : Color.FromArgb(255, 213, 79))
            : Color.FromArgb(239, 108, 108);
        using var accentBrush = new SolidBrush(accentColor);
        g.FillRectangle(accentBrush, 1f, 1f, Sf(4f, scale), headerH);

        // Header Line 1: Title + Top-right control buttons
        using var titleBrush = new SolidBrush(Color.FromArgb(238, 246, 255));
        g.DrawString(
            "HUMANKIND LLM 竞技场 · 交互监视台",
            _titleFont!,
            titleBrush,
            new RectangleF(Sf(13f, scale), Sf(7f, scale), leftW - Sf(228f, scale), Sf(21f, scale)),
            _ellipsisFormat);

        float btnY = Sf(6f, scale);
        float btnH = Sf(20f, scale);
        float rightCursor = leftW - Sf(10f, scale);

        // [折叠F7]
        float foldW = Sf(56f, scale);
        rightCursor -= foldW;
        DrawPillButton(g, new RectangleF(rightCursor, btnY, foldW, btnH), "btn-fold", "— 折叠", Color.FromArgb(165, 206, 232), false, ToggleMiniCollapsed);

        // [穿透F6]
        rightCursor -= Sf(4f, scale);
        float ptW = Sf(60f, scale);
        rightCursor -= ptW;
        DrawPillButton(g, new RectangleF(rightCursor, btnY, ptW, btnH), "btn-clickthrough",
            _clickThrough ? "穿透:开" : "穿透F6",
            _clickThrough ? Color.FromArgb(255, 213, 79) : Color.FromArgb(150, 178, 204),
            _clickThrough, ToggleClickThrough);

        // [归位] if dragged
        if (_userDraggedManually)
        {
            rightCursor -= Sf(4f, scale);
            float snapW = Sf(44f, scale);
            rightCursor -= snapW;
            DrawPillButton(g, new RectangleF(rightCursor, btnY, snapW, btnH), "btn-reanchor", "归位", Color.FromArgb(129, 199, 132), false, () =>
            {
                _userDraggedManually = false;
                UpdateWindowAnchor();
                Invalidate();
            });
        }

        // Header Line 2: Turn | Mode | Vision + inline quick control buttons
        string modeLabel = FormatRenderMode(snap.RenderMode);
        string visionLabel = FormatVisionMode(snap.VisionMode, snap.VisionEmpireIndex);
        string turnPart = snap.CurrentTurn > 0 ? $"回合 T{snap.CurrentTurn}/{snap.MaxTurns}" : "等待回合";
        string line2 = $"{turnPart}  |  {modeLabel}  |  {visionLabel}";
        using var subBrush = new SolidBrush(Color.FromArgb(165, 206, 232));
        g.DrawString(line2, _subFont!, subBrush, new RectangleF(Sf(13f, scale), Sf(31f, scale), leftW - Sf(186f, scale), Sf(17f, scale)), _ellipsisFormat);

        float quickY = Sf(29f, scale);
        float omniW = Sf(66f, scale);
        float rendW = Sf(78f, scale);
        bool isOmni = snap.VisionMode.Equals("OmniVision", StringComparison.OrdinalIgnoreCase);
        DrawPillButton(g, new RectangleF(leftW - Sf(10f, scale) - omniW, quickY, omniW, Sf(19f, scale)),
            "btn-omni", "全图视角", Color.FromArgb(77, 208, 225), isOmni, () =>
            {
                ShowToast("已请求切换为全图上帝视角");
                _ = _tracker.SetSpectatorVisionAsync("OmniVision", 0);
            });
        DrawPillButton(g, new RectangleF(leftW - Sf(14f, scale) - omniW - rendW, quickY, rendW, Sf(19f, scale)),
            "btn-render", snap.RenderMode.Equals("Normal", StringComparison.OrdinalIgnoreCase) ? "切无渲染" : "切3D画面",
            Color.FromArgb(129, 199, 132), false, () =>
            {
                ShowToast("已切换 3D / 无渲染模式");
                _ = _tracker.ToggleRenderModeAsync();
            });

        // Header Line 3: Model | Calls | Tokens | Failures summary
        string modelShort = string.IsNullOrWhiteSpace(snap.ModelName) ? "检测活跃对局..." : snap.ModelName;
        string effPart = string.IsNullOrWhiteSpace(snap.ReasoningEffort) ? "" : $"({snap.ReasoningEffort})";
        string tokenPart = snap.TotalLlmCalls > 0
            ? $"调用{snap.TotalLlmCalls}次 · 入{FormatK(snap.TotalPromptTokens)}/出{FormatK(snap.TotalCompletionTokens)}(思{FormatK(snap.TotalReasoningTokens)})"
            : "等待首次调用...";
        string failPart = snap.TotalRealFailures > 0 ? $" · 失败{snap.TotalRealFailures}" : "";
        using var mutedBrush = new SolidBrush(Color.FromArgb(132, 154, 178));
        g.DrawString($"模型: {modelShort}{effPart} | {tokenPart}{failPart}", _subFont!, mutedBrush,
            new RectangleF(Sf(13f, scale), Sf(51f, scale), leftW - Sf(24f, scale), Sf(17f, scale)), _ellipsisFormat);

        float y = Sf(78f, scale);

        // Section 1: Clickable Empire Cards
        DrawSectionHeader(g, "大模型帝国状态 (点击卡片查看详情)", snap.CurrentTurn > 0 ? $"本回合 {snap.CurrentTurnElapsedSec:F0}s" : "", 0, leftW, scale, ref y);

        if (snap.Empires.Count == 0)
        {
            g.DrawString("  等待对局快照或读取 runs 目录...", _summaryFont!, mutedBrush,
                new RectangleF(Sf(12f, scale), y + Sf(6f, scale), leftW - Sf(24f, scale), Sf(20f, scale)), _ellipsisFormat);
            y += Sf(42f, scale);
        }
        else
        {
            foreach (var emp in snap.Empires)
            {
                DrawClickableEmpireCard(g, emp, leftW, scale, y);
                y += Sf(46f, scale);
            }
        }

        // Section 2: Filterable & Clickable Operations Stream
        y += Sf(4f, scale);
        DrawOpsHeaderWithFilters(g, snap, leftW, scale, ref y);

        var filteredOps = _tracker.GetFilteredOperations(MaxVisibleOps, _opFilterEmpire, _opFilterOnlyFailures);
        float footerReserve = Sf(28f, scale);

        if (filteredOps.Count == 0)
        {
            g.DrawString("  当前筛选条件下暂无操作记录", _summaryFont!, mutedBrush,
                new RectangleF(Sf(12f, scale), y + Sf(4f, scale), leftW - Sf(24f, scale), Sf(18f, scale)), _ellipsisFormat);
        }
        else
        {
            float rowStep = Sf(23f, scale);
            for (int i = 0; i < filteredOps.Count; i++)
            {
                if (y + rowStep > h - footerReserve) break;
                DrawClickableOperationRow(g, filteredOps[i], i, leftW, scale, y);
                y += rowStep;
            }
        }
    }

    private void DrawClickableEmpireCard(Graphics g, EmpireLiveStatusRow emp, int leftW, float scale, float y)
    {
        Color empColor = EmpirePalette[Math.Abs(emp.EmpireIndex) % EmpirePalette.Length];
        float cardH = Sf(42f, scale);
        var cardRect = new RectangleF(Sf(8f, scale), y, leftW - Sf(16f, scale), cardH);
        string key = $"emp-card-{emp.EmpireIndex}";
        bool isSelected = _selectedEmpireIndex == emp.EmpireIndex;
        bool isHover = _hoveredKey == key;

        int capturedIdx = emp.EmpireIndex;
        _hitRegions.Add(new HitRegion(cardRect, key, () =>
        {
            if (_selectedEmpireIndex == capturedIdx)
                CloseInspector();
            else
                SelectEmpire(capturedIdx);
        }));

        Color bg = isSelected
            ? Color.FromArgb(30, 48, 72)
            : (isHover ? Color.FromArgb(25, 38, 56) : Color.FromArgb(19, 28, 42));
        using var cardBg = new SolidBrush(bg);
        g.FillRectangle(cardBg, cardRect);

        if (isSelected || isHover)
        {
            using var hlPen = new Pen(isSelected ? empColor : Color.FromArgb(95, empColor), Math.Max(1f, Sf(1.2f, scale)));
            g.DrawRectangle(hlPen, cardRect.X, cardRect.Y, cardRect.Width, cardRect.Height);
        }

        using var stripeBrush = new SolidBrush(empColor);
        g.FillRectangle(stripeBrush, cardRect.X, cardRect.Y, Sf(4f, scale), cardH);

        // Top line: E0 Culture (E1) | Stats | Phase
        using var empBrush = new SolidBrush(empColor);
        g.DrawString($"E{emp.EmpireIndex} {emp.FactionDisplay} (E{emp.EraIndex})", _empNameFont!, empBrush,
            new RectangleF(Sf(17f, scale), y + Sf(3.5f, scale), Sf(156f, scale), Sf(18f, scale)), _ellipsisFormat);

        string failBadge = emp.FailedActionCount > 0 ? $" ✗{emp.FailedActionCount}" : "";
        string battleTag = emp.IsInBattle==true ? " [战]" : emp.IsInBattle==false ? "" : " [?]";
        string starText = emp.EraStarsRequired > 0 ? $"★{emp.EraStarsCount}/{emp.EraStarsRequired}" : $"★{emp.EraStarsCount}";
        string stats = $"名望{emp.Fame:F0} {starText} 城{emp.CityCount} 领{emp.TerritoryCount} 军{emp.ArmyCount}{battleTag}{failBadge}";
        using var statsBrush = new SolidBrush(Color.FromArgb(196, 212, 228));
        g.DrawString(stats, _empMetaFont!, statsBrush,
            new RectangleF(Sf(174f, scale), y + Sf(4.5f, scale), leftW - Sf(326f, scale), Sf(17f, scale)), _ellipsisFormat);

        Color phaseColor = emp.Phase switch
        {
            EmpireLivePhase.Ready => Color.FromArgb(105, 240, 174),
            EmpireLivePhase.Thinking => Color.FromArgb(255, 213, 79),
            EmpireLivePhase.Executing => Color.FromArgb(79, 195, 247),
            EmpireLivePhase.Error => Color.FromArgb(255, 138, 128),
            EmpireLivePhase.Eliminated => Color.FromArgb(158, 158, 158),
            _ => Color.FromArgb(150, 170, 192)
        };
        using var phaseBrush = new SolidBrush(phaseColor);
        g.DrawString(emp.PhaseText, _sectionFont!, phaseBrush,
            new RectangleF(leftW - Sf(150f, scale), y + Sf(4f, scale), Sf(136f, scale), Sf(18f, scale)), _rightAlignFormat);

        // Bottom line: Summary + Inspect cue
        string summaryText = string.IsNullOrWhiteSpace(emp.LatestSummary)
            ? "等待模型首轮决策摘要..."
            : $"意图: {ActionSummaryFormatter.Truncate(emp.LatestSummary, 54)}";
        using var summaryBrush = new SolidBrush(Color.FromArgb(152, 174, 198));
        g.DrawString(summaryText, _summaryFont!, summaryBrush,
            new RectangleF(Sf(17f, scale), y + Sf(23f, scale), leftW - Sf(170f, scale), Sf(16f, scale)), _ellipsisFormat);

        string cue = isSelected
            ? "◀ 正在检视"
            : (isHover ? "点击检视详情 ▶" : (emp.LatestSummaryTurn is > 0 ? $"T{emp.LatestSummaryTurn} · 思{(emp.LatestReasoningTokens is int rt ? FormatK(rt) : "—")} · {(emp.LatestLatencySec is double sec ? $"{sec:F1}s" : "—")}" : "点击检视 ▶"));
        using var cueBrush = new SolidBrush(isSelected || isHover ? empColor : Color.FromArgb(115, 142, 168));
        g.DrawString(cue, _footerFont!, cueBrush,
            new RectangleF(leftW - Sf(152f, scale), y + Sf(23.5f, scale), Sf(138f, scale), Sf(15f, scale)), _rightAlignFormat);
    }

    private void DrawOpsHeaderWithFilters(Graphics g, OverlaySnapshot snap, int leftW, float scale, ref float y)
    {
        float barH = Sf(23f, scale);
        using var barBrush = new SolidBrush(Color.FromArgb(24, 38, 56));
        g.FillRectangle(barBrush, Sf(8f, scale), y, leftW - Sf(16f, scale), barH);

        using var textBrush = new SolidBrush(Color.FromArgb(144, 202, 249));
        g.DrawString("▸ 实时操作流 (点击行查诊断)", _sectionFont!, textBrush,
            new RectangleF(Sf(13f, scale), y + Sf(4f, scale), Sf(200f, scale), Sf(16f, scale)), _ellipsisFormat);

        // Filter pills on right side of header bar
        float px = leftW - Sf(12f, scale);
        float py = y + Sf(2.5f, scale);
        float ph = Sf(18f, scale);

        // Empire filters E3..E0 (right-to-left)
        int maxEmp = Math.Max(4, snap.Empires.Count);
        for (int e = maxEmp - 1; e >= 0; e--)
        {
            int capturedE = e;
            float pw = Sf(28f, scale);
            px -= pw;
            Color c = EmpirePalette[capturedE % EmpirePalette.Length];
            bool active = _opFilterEmpire == capturedE;
            DrawPillButton(g, new RectangleF(px, py, pw, ph), $"flt-e{capturedE}", $"E{capturedE}", c, active, () =>
            {
                _opFilterEmpire = _opFilterEmpire == capturedE ? null : capturedE;
                UpdateDynamicBounds();
                Invalidate();
            });
            px -= Sf(3f, scale);
        }

        // [仅失败]
        float failW = Sf(52f, scale);
        px -= failW;
        DrawPillButton(g, new RectangleF(px, py, failW, ph), "flt-fail", "仅失败✗",
            Color.FromArgb(255, 118, 117), _opFilterOnlyFailures, () =>
            {
                _opFilterOnlyFailures = !_opFilterOnlyFailures;
                UpdateDynamicBounds();
                Invalidate();
            });
        px -= Sf(3f, scale);

        // [全部]
        float allW = Sf(38f, scale);
        px -= allW;
        bool isAll = !_opFilterEmpire.HasValue && !_opFilterOnlyFailures;
        DrawPillButton(g, new RectangleF(px, py, allW, ph), "flt-all", "全部",
            Color.FromArgb(144, 202, 249), isAll, () =>
            {
                _opFilterEmpire = null;
                _opFilterOnlyFailures = false;
                UpdateDynamicBounds();
                Invalidate();
            });

        y += Sf(27f, scale);
    }

    private void DrawClickableOperationRow(Graphics g, OperationFeedItem op, int index, int leftW, float scale, float y)
    {
        float rowH = Sf(21f, scale);
        var rowRect = new RectangleF(Sf(8f, scale), y, leftW - Sf(16f, scale), rowH);
        string key = $"op-row-{index}";
        bool isHover = _hoveredKey == key;

        int capturedEmp = op.EmpireIndex;
        int capturedTurn = op.Turn;
        _hitRegions.Add(new HitRegion(rowRect, key, () =>
        {
            SelectEmpire(capturedEmp, capturedTurn, InspectorTabKind.CommandDiagnostics);
        }));

        if (isHover)
        {
            using var hoverBg = new SolidBrush(Color.FromArgb(30, 48, 72));
            g.FillRectangle(hoverBg, rowRect);
        }
        else if (index % 2 == 0)
        {
            using var rowBg = new SolidBrush(Color.FromArgb(17, 25, 37));
            g.FillRectangle(rowBg, rowRect);
        }

        Color empColor = EmpirePalette[Math.Abs(op.EmpireIndex) % EmpirePalette.Length];

        using var turnBrush = new SolidBrush(Color.FromArgb(124, 148, 172));
        g.DrawString($"T{op.Turn}", _opMonoFont!, turnBrush,
            new RectangleF(Sf(13f, scale), y + Sf(4f, scale), Sf(36f, scale), Sf(15f, scale)), _ellipsisFormat);

        using var empBrush = new SolidBrush(empColor);
        g.DrawString($"E{op.EmpireIndex}", _opMonoFont!, empBrush,
            new RectangleF(Sf(50f, scale), y + Sf(4f, scale), Sf(26f, scale), Sf(15f, scale)), _ellipsisFormat);

        using var catBg = new SolidBrush(Color.FromArgb(38, op.CategoryColor.R, op.CategoryColor.G, op.CategoryColor.B));
        g.FillRectangle(catBg, Sf(77f, scale), y + Sf(2.5f, scale), Sf(36f, scale), Sf(16f, scale));
        using var catBrush = new SolidBrush(op.CategoryColor);
        g.DrawString(op.CategoryTag, _footerFont!, catBrush,
            new RectangleF(Sf(79f, scale), y + Sf(3.5f, scale), Sf(34f, scale), Sf(15f, scale)), _ellipsisFormat);

        using var descBrush = new SolidBrush(Color.FromArgb(224, 234, 246));
        g.DrawString(op.Description, _opFont!, descBrush,
            new RectangleF(Sf(119f, scale), y + Sf(3f, scale), leftW - Sf(190f, scale), Sf(16f, scale)), _ellipsisFormat);

        Color outColor = op.Outcome switch
        {
            ActionOutcomeKind.Succeeded => Color.FromArgb(105, 240, 174),
            ActionOutcomeKind.PendingVerification => Color.FromArgb(255, 213, 79),
            _ => Color.FromArgb(255, 118, 117)
        };
        using var outBrush = new SolidBrush(outColor);
        g.DrawString(op.OutcomeLabel, _footerFont!, outBrush,
            new RectangleF(leftW - Sf(70f, scale), y + Sf(3.5f, scale), Sf(58f, scale), Sf(15f, scale)), _rightAlignFormat);
    }

    private void DrawRightInspectorChrome(Graphics g, OverlaySnapshot snap, int x0, int panelW, int h, float scale, bool drawTextDirectly)
    {
        int empIdx = _selectedEmpireIndex!.Value;
        Color empColor = EmpirePalette[Math.Abs(empIdx) % EmpirePalette.Length];

        // Inspector header background
        float headerH = Sf(74f, scale);
        using var hdrBg = new SolidBrush(Color.FromArgb(18, 28, 43));
        g.FillRectangle(hdrBg, x0 + 1f, 1f, panelW - 2f, headerH);

        // Row 1: Empire Switcher pills + Title + [✕ 收起]
        float px = x0 + Sf(10f, scale);
        float py = Sf(7f, scale);
        float ph = Sf(21f, scale);
        int empCount = Math.Max(4, snap.Empires.Count);
        for (int i = 0; i < empCount; i++)
        {
            int captured = i;
            float pw = Sf(34f, scale);
            Color c = EmpirePalette[captured % EmpirePalette.Length];
            DrawPillButton(g, new RectangleF(px, py, pw, ph), $"insp-emp-{captured}", $"E{captured}", c, captured == empIdx, () => SelectEmpire(captured));
            px += pw + Sf(4f, scale);
        }

        string title = _currentBundle?.HeaderSubtitle ?? $"帝国 E{empIdx} 深度检视器";
        using var titleBrush = new SolidBrush(empColor);
        g.DrawString(title, _empNameFont!, titleBrush,
            new RectangleF(px + Sf(6f, scale), Sf(9f, scale), x0 + panelW - px - Sf(80f, scale), Sf(18f, scale)), _ellipsisFormat);

        float closeW = Sf(62f, scale);
        DrawPillButton(g, new RectangleF(x0 + panelW - Sf(10f, scale) - closeW, py, closeW, ph),
            "insp-close", "✕ 收起", Color.FromArgb(255, 138, 128), false, CloseInspector);

        // Row 2: Turn Navigator + Camera Sync Buttons
        float r2Y = Sf(38f, scale);
        float r2H = Sf(22f, scale);
        float tx = x0 + Sf(10f, scale);

        DrawPillButton(g, new RectangleF(tx, r2Y, Sf(28f, scale), r2H), "insp-prev", "◀", Color.FromArgb(165, 206, 232), false, () => NavigateTurn(-1));
        tx += Sf(32f, scale);

        int shownTurn = _inspectedTurn > 0 ? _inspectedTurn : Math.Max(1, snap.CurrentTurn);
        string turnBadge = _followLatestTurn ? $"第 T{shownTurn} 回合 (实时)" : $"第 T{shownTurn} 回合 (历史)";
        using var turnBg = new SolidBrush(Color.FromArgb(25, 38, 56));
        float turnBoxW = Sf(134f, scale);
        g.FillRectangle(turnBg, tx, r2Y, turnBoxW, r2H);
        using var turnBrush = new SolidBrush(Color.FromArgb(228, 240, 252));
        g.DrawString(turnBadge, _subFont!, turnBrush, new RectangleF(tx, r2Y, turnBoxW, r2H), _centerFormat);
        tx += turnBoxW + Sf(4f, scale);

        DrawPillButton(g, new RectangleF(tx, r2Y, Sf(28f, scale), r2H), "insp-next", "▶", Color.FromArgb(165, 206, 232), false, () => NavigateTurn(1));
        tx += Sf(32f, scale);

        DrawPillButton(g, new RectangleF(tx, r2Y, Sf(68f, scale), r2H), "insp-live",
            _followLatestTurn ? "● 跟随中" : "回到最新",
            Color.FromArgb(105, 240, 174), _followLatestTurn, () =>
            {
                _followLatestTurn = true;
                _inspectedTurn = Math.Max(1, _tracker.GetSnapshot().CurrentTurn);
                _lastBundleKey = string.Empty;
                EnsureInspectorBundleUpToDate(_tracker.GetSnapshot());
                Invalidate();
            });

        // Camera Sync right-aligned
        float camW = Sf(116f, scale);
        bool lockedToThis = snap.VisionMode.Equals("Empire", StringComparison.OrdinalIgnoreCase) && snap.VisionEmpireIndex == empIdx;
        DrawPillButton(g, new RectangleF(x0 + panelW - Sf(10f, scale) - camW, r2Y, camW, r2H),
            "insp-vision-emp", $"锁定 E{empIdx} 游戏视野", empColor, lockedToThis, () =>
            {
                ShowToast($"游戏视野已切换至 E{empIdx}");
                _ = _tracker.SetSpectatorVisionAsync("Empire", empIdx);
            });

        // Row 3: 5 Inspector Tabs
        float tabY = Sf(76f, scale);
        float tabH = Sf(24f, scale);
        float tabGap = Sf(5f, scale);
        float totalTabsW = panelW - Sf(20f, scale);
        float eachTabW = (totalTabsW - tabGap * (InspectorTabs.Length - 1)) / InspectorTabs.Length;

        for (int i = 0; i < InspectorTabs.Length; i++)
        {
            var (tabKind, label) = InspectorTabs[i];
            float rx = x0 + Sf(10f, scale) + i * (eachTabW + tabGap);
            bool active = _activeTab == tabKind;
            var capturedTab = tabKind;
            DrawPillButton(g, new RectangleF(rx, tabY, eachTabW, tabH), $"insp-tab-{i}", label,
                active ? empColor : Color.FromArgb(165, 200, 228), active, () =>
                {
                    _activeTab = capturedTab;
                    ApplyActiveTabText();
                    Invalidate();
                });
        }

        // Content box frame
        float boxX = x0 + Sf(8f, scale);
        float boxY = Sf(104f, scale);
        float boxW = panelW - Sf(16f, scale);
        float boxH = h - boxY - Sf(28f, scale);
        using var boxBg = new SolidBrush(Color.FromArgb(14, 21, 32));
        g.FillRectangle(boxBg, boxX, boxY, boxW, boxH);
        using var boxBorder = new Pen(Color.FromArgb(36, 62, 92), 1f);
        g.DrawRectangle(boxBorder, boxX, boxY, boxW, boxH);

        if (drawTextDirectly && _currentBundle != null && _currentBundle.TabTexts.TryGetValue(_activeTab, out string? txt))
        {
            using var contentBrush = new SolidBrush(Color.FromArgb(224, 234, 246));
            using var wrapFmt = new StringFormat { Trimming = StringTrimming.EllipsisCharacter };
            g.DrawString(txt, _opFont!, contentBrush,
                new RectangleF(boxX + Sf(8f, scale), boxY + Sf(6f, scale), boxW - Sf(16f, scale), boxH - Sf(12f, scale)),
                wrapFmt);
        }
    }

    private void DrawFooterBar(Graphics g, OverlaySnapshot snap, int w, int h, float scale)
    {
        float footerH = Sf(25f, scale);
        float footerY = h - footerH - 1f;
        using var footerBg = new SolidBrush(Color.FromArgb(17, 25, 38));
        g.FillRectangle(footerBg, 1f, footerY, w - 2f, footerH);
        using var divPen = new Pen(Color.FromArgb(35, 58, 84), 1f);
        g.DrawLine(divPen, 1f, footerY, w - 2f, footerY);

        string text = DateTime.UtcNow < _statusToastUntilUtc && !string.IsNullOrEmpty(_statusToast)
            ? $"✓ {_statusToast}"
            : "点击任意帝国卡片或操作记录查看详情/思考/诊断  |  [F6] 鼠标穿透  [F7] 折叠/展开  [Ctrl+F11] 显示/隐藏  |  拖拽标题栏可移动";

        using var footerBrush = new SolidBrush(
            DateTime.UtcNow < _statusToastUntilUtc
                ? Color.FromArgb(105, 240, 174)
                : Color.FromArgb(124, 152, 180));
        g.DrawString(text, _footerFont!, footerBrush,
            new RectangleF(Sf(12f, scale), footerY + Sf(5.5f, scale), w - Sf(24f, scale), Sf(16f, scale)), _ellipsisFormat);
    }

    private void DrawSectionHeader(Graphics g, string title, string rightHint, int x0, int width, float scale, ref float y)
    {
        float barH = Sf(21f, scale);
        using var barBrush = new SolidBrush(Color.FromArgb(24, 38, 56));
        g.FillRectangle(barBrush, x0 + Sf(8f, scale), y, width - Sf(16f, scale), barH);

        using var textBrush = new SolidBrush(Color.FromArgb(144, 202, 249));
        g.DrawString($"▸ {title}", _sectionFont!, textBrush,
            new RectangleF(x0 + Sf(14f, scale), y + Sf(3f, scale), width - Sf(120f, scale), Sf(17f, scale)), _ellipsisFormat);

        if (!string.IsNullOrEmpty(rightHint))
        {
            using var hintBrush = new SolidBrush(Color.FromArgb(120, 146, 174));
            g.DrawString(rightHint, _footerFont!, hintBrush,
                new RectangleF(x0 + width - Sf(120f, scale), y + Sf(4f, scale), Sf(106f, scale), Sf(15f, scale)), _rightAlignFormat);
        }

        y += Sf(25f, scale);
    }

    private void DrawPillButton(Graphics g, RectangleF rect, string key, string text, Color accent, bool active, Action onClick)
    {
        _hitRegions.Add(new HitRegion(rect, key, onClick));
        bool hover = _hoveredKey == key;

        Color fill = active
            ? Color.FromArgb(72, accent.R, accent.G, accent.B)
            : (hover ? Color.FromArgb(48, accent.R, accent.G, accent.B) : Color.FromArgb(26, 40, 58));

        using var fillBrush = new SolidBrush(fill);
        g.FillRectangle(fillBrush, rect);

        Color borderColor = active || hover ? accent : Color.FromArgb(58, 86, 118);
        using var pen = new Pen(borderColor, 1f);
        g.DrawRectangle(pen, rect.X, rect.Y, rect.Width, rect.Height);

        using var txtBrush = new SolidBrush(active || hover ? Color.White : accent);
        g.DrawString(text, _btnFont!, txtBrush, rect, _centerFormat);
    }
}
