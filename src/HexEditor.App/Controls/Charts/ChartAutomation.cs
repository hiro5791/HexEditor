using HexEditor.App.Services;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI.ViewManagement;

namespace HexEditor.App.Controls.Charts;

/// <summary>
/// グラフの描画上の項目 (棒、ブロック、帯の区間)。UI 要素は作らず、UI オートメーションの子 (仮想の要素) として見せる (06 の 0.4)。
/// </summary>
public interface IChartItems
{
    int ItemCount { get; }

    string ItemName(int index);

    string ItemAutomationId(int index);

    /// <summary>描画面 (グラフの要素) の中の位置。</summary>
    Rect ItemBounds(int index);

    /// <summary>描画の情報 (模様のリソース名など)。</summary>
    string ItemStatus(int index);

    /// <summary>項目を実行する (棒のダブルクリックと同じ)。実行できなければ false。</summary>
    bool InvokeItem(int index);

    /// <summary>選べる項目 (エントロピーグラフのブロック)。選べなければ -1 を返す。</summary>
    int SelectedItem { get; }

    bool CanSelect { get; }

    void SelectItem(int index);
}

/// <summary>グラフの UI オートメーション: 名前と要約、子は項目ごとの仮想の要素 (上限 <see cref="MaxChildren"/> 個)。</summary>
public sealed partial class ChartAutomationPeer(FrameworkElement owner, IChartItems items, string className) : FrameworkElementAutomationPeer(owner), ISelectionProvider
{
    public const int MaxChildren = 4096;

    private List<AutomationPeer>? _children;
    private int _childrenFor = -1;

    internal FrameworkElement Owner => owner;

    internal IChartItems Items => items;

    public bool CanSelectMultiple => false;

    public bool IsSelectionRequired => false;

    public IRawElementProviderSimple[] GetSelection() =>
        items.CanSelect && items.SelectedItem >= 0 && items.SelectedItem < Math.Min(items.ItemCount, MaxChildren)
            ? [ProviderFromPeer(Children()[items.SelectedItem])]
            : [];

    internal void Invalidate() => _children = null;

    protected override object? GetPatternCore(PatternInterface patternInterface) =>
        patternInterface == PatternInterface.Selection && items.CanSelect ? this : base.GetPatternCore(patternInterface);

    protected override AutomationControlType GetAutomationControlTypeCore() =>
        items.CanSelect ? AutomationControlType.List : AutomationControlType.Image;

    protected override string GetClassNameCore() => className;

    protected override bool IsKeyboardFocusableCore() => owner is Control { IsTabStop: true };

    protected override IList<AutomationPeer> GetChildrenCore() => Children();

    internal List<AutomationPeer> Children()
    {
        int count = Math.Min(items.ItemCount, MaxChildren);
        if (_children is null || _childrenFor != count)
        {
            _children = [.. Enumerable.Range(0, count).Select(i => (AutomationPeer)new ChartItemAutomationPeer(this, i))];
            _childrenFor = count;
        }

        return _children;
    }

    internal Rect ToScreen(Rect local)
    {
        if (owner.XamlRoot is null)
        {
            return local;
        }

        Rect bounds = owner.TransformToVisual(null).TransformBounds(local);
        double scale = owner.XamlRoot.RasterizationScale;
        var origin = new NativePoint();
        nint hwnd = Microsoft.UI.Win32Interop.GetWindowFromWindowId(owner.XamlRoot.ContentIslandEnvironment.AppWindowId);
        if (hwnd != 0)
        {
            ClientToScreen(hwnd, ref origin);
        }

        return new Rect(origin.X + (bounds.X * scale), origin.Y + (bounds.Y * scale), bounds.Width * scale, bounds.Height * scale);
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    [return: System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.Bool)]
    private static extern bool ClientToScreen(nint hwnd, ref NativePoint point);

    internal AutomationPeer? Sibling(ChartItemAutomationPeer item, int delta)
    {
        List<AutomationPeer> list = Children();
        int i = item.Index + delta;
        return i >= 0 && i < list.Count ? list[i] : null;
    }

    internal IRawElementProviderSimple Provider(AutomationPeer peer) => ProviderFromPeer(peer);

    /// <summary>選んでいる項目が変わったことを知らせる。</summary>
    internal void RaiseSelected(int index)
    {
        List<AutomationPeer> list = Children();
        if (index >= 0 && index < list.Count)
        {
            list[index].RaiseAutomationEvent(AutomationEvents.SelectionItemPatternOnElementSelected);
        }
    }
}

/// <summary>グラフの項目 1 つ (名前、境界、描画の情報、実行・選択)。</summary>
public sealed partial class ChartItemAutomationPeer(ChartAutomationPeer chart, int index) : AutomationPeer, IInvokeProvider, ISelectionItemProvider
{
    internal int Index => index;

    public bool IsSelected => chart.Items.SelectedItem == index;

    public IRawElementProviderSimple SelectionContainer => chart.Provider(chart);

    public void Invoke() => chart.Items.InvokeItem(index);

    public void AddToSelection() => Select();

    public void RemoveFromSelection()
    {
    }

    public void Select() => chart.Items.SelectItem(index);

    protected override object? GetPatternCore(PatternInterface patternInterface) => patternInterface switch
    {
        PatternInterface.Invoke => this,
        PatternInterface.SelectionItem when chart.Items.CanSelect => this,
        _ => null,
    };

    protected override AutomationControlType GetAutomationControlTypeCore() =>
        chart.Items.CanSelect ? AutomationControlType.ListItem : AutomationControlType.DataItem;

    protected override string GetClassNameCore() => "ChartItem";

    protected override string GetAutomationIdCore() => chart.Items.ItemAutomationId(index);

    protected override string GetNameCore() => chart.Items.ItemName(index);

    protected override string GetItemStatusCore() => chart.Items.ItemStatus(index);

    protected override Rect GetBoundingRectangleCore() => chart.ToScreen(chart.Items.ItemBounds(index));

    protected override bool IsContentElementCore() => true;

    protected override bool IsControlElementCore() => true;

    protected override bool IsKeyboardFocusableCore() => false;

    protected override bool IsOffscreenCore() => chart.Items.ItemBounds(index).Width <= 0;

    protected override bool IsEnabledCore() => true;

    protected override AutomationPeer GetLabeledByCore() => null!;

    protected override object? NavigateCore(AutomationNavigationDirection direction) => direction switch
    {
        AutomationNavigationDirection.Parent => chart,
        AutomationNavigationDirection.NextSibling => chart.Sibling(this, 1),
        AutomationNavigationDirection.PreviousSibling => chart.Sibling(this, -1),
        _ => null,
    };

    protected override IList<AutomationPeer> GetChildrenCore() => [];
}

/// <summary>グラフの共通の道具: テーマの色、ハイコントラストの判定、色以外で区別するための模様。</summary>
internal static class ChartSupport
{
    private static readonly AccessibilitySettings Accessibility = new();

    /// <summary>テスト用の模擬のハイコントラスト。</summary>
    public static bool ForcedHighContrast { get; set; }

    public static bool IsHighContrast => ForcedHighContrast || Accessibility.HighContrast;

    public static Brush Brush(string key, FrameworkElement scope) => AnnotationBrushes.Get(key, scope, IsHighContrast);

    /// <summary>テーマ・コントラストテーマの色が変わった (UI スレッド。ウィンドウの見えない見本のブラシが変わった時)。</summary>
    public static event Action? ColorsChanged;

    internal static void RaiseColorsChanged() => ColorsChanged?.Invoke();

    /// <summary>
    /// テーマ・コントラストテーマが変わったら描き直す。ブラシを描いた時に読み込む要素用。ハイコントラストの切り替えでは
    /// ActualThemeChanged が来ない場合があるため、<see cref="ColorsChanged"/> も見る (画面にある間だけ購読する)。
    /// </summary>
    public static void RedrawOnThemeChange(FrameworkElement element, Action redraw)
    {
        element.ActualThemeChanged += (_, _) => redraw();

        // ブラシが変わった直後は、ハイコントラストかどうかの判定 (AccessibilitySettings) がまだ古いことがあるため、少し後にもう一度描く。
        DispatcherQueueTimer? later = null;
        void OnColors()
        {
            redraw();
            later ??= element.DispatcherQueue.CreateTimer();
            later.Interval = TimeSpan.FromMilliseconds(800);
            later.IsRepeating = false;
            later.Tick -= Later;
            later.Tick += Later;
            later.Start();
        }

        void Later(DispatcherQueueTimer t, object o) => redraw();
        Action onColors = OnColors;
        element.Loaded += (_, _) =>
        {
            ColorsChanged -= onColors;
            ColorsChanged += onColors;
        };
        element.Unloaded += (_, _) => ColorsChanged -= onColors;
    }

    public static Windows.UI.Color Color(string key, FrameworkElement scope) =>
        Brush(key, scope) is SolidColorBrush s ? s.Color : default;

    /// <summary>1 回の模様で作る形の数の上限 (大きすぎる矩形・細かすぎる間隔で描画の要素が際限なく増えないため)。</summary>
    public const int MaxPatternShapes = 20_000;

    /// <summary>
    /// 模様の形 (リソース名 Pattern_*): 斜線、交差、点、横線、縦線、市松、なし。<paramref name="r"/> の中を <paramref name="step"/> の間隔で描く。
    /// 返す <see cref="GeometryGroup"/> の子は線・矩形・楕円だけ。複数の矩形の模様を 1 つの Path にまとめるときは、この戻り値を別の
    /// GeometryGroup の子にせず (入れ子の GeometryGroup は WinUI の描画を 0xC000027B で落とす)、<see cref="AddPattern"/> で平らに足す。
    /// </summary>
    public static GeometryGroup Pattern(string pattern, Rect r, double step = 6)
    {
        var group = new GeometryGroup();
        AddPattern(group, pattern, r, step);
        return group;
    }

    /// <summary>
    /// 模様の形を <paramref name="target"/> の子として平らに足す (GeometryGroup を入れ子にしない。入れ子の GeometryGroup は、数が多いと
    /// WinUI の描画が stowed exception (0xC000027B) でプロセスごと落ちる。フェーズ 6 の監査)。矩形が空・無限・NaN のとき、間隔が 1 未満の
    /// ときは何も足さない。
    /// </summary>
    public static void AddPattern(GeometryGroup target, string pattern, Rect r, double step = 6)
    {
        if (!double.IsFinite(r.X) || !double.IsFinite(r.Y) || !double.IsFinite(r.Width) || !double.IsFinite(r.Height) || r.Width <= 0 || r.Height <= 0
            || !double.IsFinite(step) || step < 1)
        {
            return;
        }

        GeometryCollection children = target.Children;
        int budget = MaxPatternShapes;
        void Add(Geometry g)
        {
            if (budget-- > 0)
            {
                children.Add(g);
            }
        }

        void Line(double x1, double y1, double x2, double y2) =>
            Add(new LineGeometry { StartPoint = new Point(x1, y1), EndPoint = new Point(x2, y2) });
        double right = r.X + r.Width;
        double bottom = r.Y + r.Height;
        switch (pattern)
        {
            case "Pattern_Diagonal":
            case "Pattern_Cross":
                for (double d = -r.Height; d < r.Width; d += step)
                {
                    // 右上がりの線 (傾き 1) を矩形で切る。
                    double x1 = r.X + Math.Max(0, d);
                    double y1 = bottom - Math.Max(0, -d);
                    double t = Math.Min(right - x1, y1 - r.Y);
                    Line(x1, y1, x1 + t, y1 - t);
                    if (pattern == "Pattern_Cross")
                    {
                        // 右下がりの線 (上下を反転)。
                        Line(x1, r.Y + (bottom - y1), x1 + t, r.Y + (bottom - y1) + t);
                    }
                }

                break;
            case "Pattern_Horizontal":
                for (double y = r.Y + (step / 2); y < bottom; y += step)
                {
                    Line(r.X, y, right, y);
                }

                break;
            case "Pattern_Vertical":
                for (double x = r.X + (step / 2); x < right; x += step)
                {
                    Line(x, r.Y, x, bottom);
                }

                break;
            case "Pattern_Dots":
                for (double y = r.Y + (step / 2); y < bottom; y += step)
                {
                    for (double x = r.X + (step / 2); x < right; x += step)
                    {
                        Add(new EllipseGeometry { Center = new Point(x, y), RadiusX = 1, RadiusY = 1 });
                    }
                }

                break;
            case "Pattern_Grid":
                // 格子 (横線と縦線)。ファイルマップの形式の構造 (ANA-34 の仕様 3)。
                for (double y = r.Y + (step / 2); y < bottom; y += step)
                {
                    Line(r.X, y, right, y);
                }

                for (double x = r.X + (step / 2); x < right; x += step)
                {
                    Line(x, r.Y, x, bottom);
                }

                break;
            case "Pattern_BackDiagonal":
                // 右下がりの斜線。
                for (double d = -r.Height; d < r.Width; d += step)
                {
                    double x1 = r.X + Math.Max(0, d);
                    double y1 = r.Y + Math.Max(0, -d);
                    double t = Math.Min(right - x1, bottom - y1);
                    Line(x1, y1, x1 + t, y1 + t);
                }

                break;
            case "Pattern_Zigzag":
                // ジグザグの横線。
                for (double y = r.Y + (step / 2); y < bottom; y += step)
                {
                    for (double x = r.X; x < right; x += step)
                    {
                        double x2 = Math.Min(right, x + (step / 2));
                        double x3 = Math.Min(right, x + step);
                        Line(x, y, x2, Math.Max(r.Y, y - (step / 3)));
                        Line(x2, Math.Max(r.Y, y - (step / 3)), x3, y);
                    }
                }

                break;
            case "Pattern_Frame":
                // 内側の枠と中央の線 (埋め込まれたファイル)。
                if (r.Width >= 3 && r.Height >= 3)
                {
                    Line(r.X + 1, r.Y + 1, right - 1, r.Y + 1);
                    Line(r.X + 1, bottom - 1, right - 1, bottom - 1);
                    Line(r.X + 1, r.Y + 1, r.X + 1, bottom - 1);
                    Line(right - 1, r.Y + 1, right - 1, bottom - 1);
                    Line(r.X + 1, r.Y + (r.Height / 2), right - 1, r.Y + (r.Height / 2));
                }

                break;
            case "Pattern_SparseDots":
                // 間隔の広い点 (標本による推定の部分)。
                for (double y = r.Y + step; y < bottom; y += step * 2)
                {
                    for (double x = r.X + step; x < right; x += step * 2)
                    {
                        Add(new RectangleGeometry { Rect = new Rect(x - 1, y - 1, 2, 2) });
                    }
                }

                break;
            case "Pattern_Checker":
                for (double y = r.Y; y < bottom; y += step)
                {
                    for (double x = r.X + ((int)((y - r.Y) / step) % 2 * step); x < right; x += step * 2)
                    {
                        Add(new RectangleGeometry { Rect = new Rect(x, y, Math.Min(step, right - x), Math.Min(step, bottom - y)) });
                    }
                }

                break;
        }
    }

    /// <summary>ツールチップの文字列を設定する (同じなら何もしない)。</summary>
    public static void SetToolTip(FrameworkElement element, string text)
    {
        if (ToolTipService.GetToolTip(element) is ToolTip tip)
        {
            if (!Equals(tip.Content, text))
            {
                tip.Content = text;
            }

            tip.IsOpen = text.Length > 0;
            return;
        }

        ToolTipService.SetToolTip(element, new ToolTip { Content = text });
    }
}
