using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;

namespace HexEditor.App;

/// <summary>
/// 入りきらないメニューの「…」(UI-03 の仕様 8)。メニューバーがタイトルバーの残りの幅に入りきらないときは、末尾のメニューから順に隠し、
/// 末尾の「…」(MenuOverflow) の中にサブメニューとして並べる (Office や VS Code と同じ)。ファイル メニューは常にメニューバーに残す。
/// <para>
/// 隠したメニュー (MenuBarItem) はメニューバーに残したまま折りたたむ。項目はふだん元のメニューにあり、「…」の中のサブメニューが
/// 表示されるとき (Loaded) にだけそのサブメニューへ移し、「…」が閉じたとき (Unloaded) に戻す。メニューの項目を探す処理
/// (MainMenu.Items から項目をたどる。テスト用の命令やプラグインのメニューなど) は、メニューの幅によらずそのまま動く。
/// </para>
/// </summary>
public sealed partial class MainWindow
{
    /// <summary>「…」がまだ表示されていないときの幅の見込み (DIP)。</summary>
    private const double MenuOverflowEstimatedWidth = 48;

    /// <summary>メニューの幅 (DIP)。表示していたときの幅を覚え、隠したメニューを戻せるかの判断に使う。</summary>
    private readonly Dictionary<MenuBarItem, double> _menuWidths = [];

    /// <summary>「…」に移したメニューと、「…」の中のサブメニュー。</summary>
    private readonly Dictionary<MenuBarItem, MenuFlyoutSubItem> _overflowSubItems = [];

    /// <summary>「…」に移したメニュー (メニューバーの順)。</summary>
    private readonly List<MenuBarItem> _overflowedMenus = [];

    /// <summary>幅を覚えたときの表示倍率 (変わったら、隠したメニューの幅を測り直す)。</summary>
    private double _menuWidthScale;

    /// <summary>メニューバーのメニュー (「…」を除く。テスト用のメニューを含む)。</summary>
    private IEnumerable<MenuBarItem> BarMenus => MainMenu.Items.Where(m => !ReferenceEquals(m, MenuOverflow));

    /// <summary>
    /// メニューバーに置ける幅に合わせて、メニューを「…」に移す・戻す。ウィンドウの幅・表示倍率・メニューの数が変わったときに
    /// (TitleBar のレイアウトのあと。MainWindow.TitleBarRegions.cs) 呼ぶ。変えたら true。
    /// </summary>
    private bool UpdateMenuOverflow()
    {
        if (AppTitleBar.Visibility != Visibility.Visible || AppTitleBar.ActualWidth <= 0 || TitleBarFixedWidth() is null)
        {
            return false;
        }

        double scale = Root.XamlRoot?.RasterizationScale ?? 1;
        if (Math.Abs(scale - _menuWidthScale) > 0.001)
        {
            // 表示倍率が変わると、隠したメニューの覚えた幅が丸めの分だけずれる。見えているメニューの幅は下で測り直す。
            _menuWidthScale = scale;
            foreach (MenuBarItem hidden in _overflowedMenus)
            {
                _menuWidths.Remove(hidden);
            }
        }

        // 見えているメニューの幅 (余白を含む、並べたときの幅) を覚える。
        List<MenuBarItem> menus = [.. BarMenus];
        double slots = 0;
        foreach (MenuBarItem menu in MainMenu.Items.Where(m => m.Visibility == Visibility.Visible && m.ActualWidth > 0))
        {
            double slot = SlotWidth(menu);
            _menuWidths[menu] = slot;
            slots += slot;
        }

        // メニューバー自体の余白 (メニューの並びの外の幅) も、置ける幅から引く。
        double available = MenuBarAvailableWidth() - (slots > 0 ? Math.Max(0, MainMenu.ActualWidth - slots) : 0);
        double[] widths = [.. menus.Select(MenuWidth)];
        int keep = menus.Count;
        if (widths.Sum() > available + 0.5)
        {
            // 「…」の分を残して、先頭から入るだけ置く。ファイル メニューは入らなくても残す (Alt → F の経路を保つ)。
            double used = _menuWidths.GetValueOrDefault(MenuOverflow, MenuOverflowEstimatedWidth);
            keep = 0;
            while (keep < menus.Count && (keep == 0 || used + widths[keep] <= available + 0.5))
            {
                used += widths[keep];
                keep++;
            }
        }

        List<MenuBarItem> overflowed = menus.GetRange(keep, menus.Count - keep);
        if (overflowed.SequenceEqual(_overflowedMenus))
        {
            return false;
        }

        ApplyMenuOverflow(menus, overflowed);
        return true;
    }

    /// <summary>
    /// メニューバーに置ける幅 (DIP): タイトルバーの幅から、固定の欄 (余白・操作ボタンの分)、メニューバーの前 (余白・アイコン・間隔)、
    /// メニューバーとタイトルの間隔、入口のボタン (アイコンだけの幅) の分を引いた幅。
    /// </summary>
    private double MenuBarAvailableWidth() =>
        AppTitleBar.ActualWidth - (TitleBarFixedWidth() ?? 0) - MainMenu.ActualOffset.X - TitleColumnSpacing - TitlePaletteReserve;

    /// <summary>メニューの幅 (DIP)。表示していないメニューは、覚えた幅か、名前の文字列の幅からの見込み。</summary>
    private double MenuWidth(MenuBarItem menu)
    {
        if (_menuWidths.TryGetValue(menu, out double width))
        {
            return width;
        }

        // 見えているメニューの、名前の文字列の幅を除いた分 (左右の余白) を足す。見えているメニューがなければ 24 DIP。
        double chrome = BarMenus.Where(m => m.Visibility == Visibility.Visible && m.ActualWidth > 0)
            .Select(m => SlotWidth(m) - TextWidth(m.Title)).DefaultIfEmpty(24).First();
        return TextWidth(menu.Title) + chrome;
    }

    /// <summary>メニューを並べたときの幅 (DIP。メニューの外側の余白を含む)。</summary>
    private static double SlotWidth(MenuBarItem menu) => LayoutInformation.GetLayoutSlot(menu).Width is var slot and > 0 ? slot : menu.ActualWidth + menu.Margin.Left + menu.Margin.Right;

    /// <summary>メニューの名前の文字列の幅 (DIP)。</summary>
    private double TextWidth(string text)
    {
        var block = new TextBlock { Text = text, FontSize = MainMenu.FontSize, FontFamily = MainMenu.FontFamily };
        block.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        return block.DesiredSize.Width;
    }

    /// <summary>メニューバーとタイトルの間隔 (LeftHeader の Grid の ColumnSpacing)。</summary>
    private double TitleColumnSpacing => MainMenu.Parent is Grid grid ? grid.ColumnSpacing : 0;

    /// <summary>
    /// TitleBar の欄のうち、LeftHeader と Content 以外 (左右の余白・操作ボタンの分・最小のドラッグ領域) の幅の合計。既定のテンプレートで
    /// なければ null。
    /// </summary>
    private double? TitleBarFixedWidth()
    {
        if (VisualTreeHelper.GetChildrenCount(AppTitleBar) == 0
            || VisualTreeHelper.GetChild(AppTitleBar, 0) is not Grid { ColumnDefinitions.Count: 12 } layoutRoot)
        {
            return null;
        }

        // 既定のテンプレートの列: 3 が LeftHeader、8 が Content。
        double others = 0;
        for (int i = 0; i < layoutRoot.ColumnDefinitions.Count; i++)
        {
            if (i is not 3 and not 8)
            {
                others += layoutRoot.ColumnDefinitions[i].ActualWidth;
            }
        }

        return others;
    }

    /// <summary>「…」に移すメニューを <paramref name="overflowed"/> にする。</summary>
    private void ApplyMenuOverflow(List<MenuBarItem> menus, List<MenuBarItem> overflowed)
    {
        foreach (MenuBarItem menu in menus)
        {
            bool hide = overflowed.Contains(menu);
            menu.Visibility = hide ? Visibility.Collapsed : Visibility.Visible;
            if (!hide && _overflowSubItems.Remove(menu, out MenuFlyoutSubItem? sub))
            {
                ReturnOverflowItems(menu, sub);
            }
        }

        _overflowedMenus.Clear();
        _overflowedMenus.AddRange(overflowed);
        MenuOverflow.Items.Clear();
        foreach (MenuBarItem menu in overflowed)
        {
            if (!_overflowSubItems.TryGetValue(menu, out MenuFlyoutSubItem? sub))
            {
                sub = CreateOverflowSubItem(menu);
                _overflowSubItems[menu] = sub;
            }

            MenuOverflow.Items.Add(sub);
        }

        MenuOverflow.Visibility = overflowed.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>「…」の中の、隠したメニューと同じ名前・アクセスキーのサブメニュー。項目は表示されるときに移す。</summary>
    private MenuFlyoutSubItem CreateOverflowSubItem(MenuBarItem menu)
    {
        var sub = new MenuFlyoutSubItem { Text = menu.Title, AccessKey = menu.AccessKey };
        AutomationProperties.SetAutomationId(sub, "Overflow_" + AutomationProperties.GetAutomationId(menu));
        sub.Loaded += (_, _) => MoveIntoOverflow(menu, sub);
        sub.Unloaded += (_, _) =>
        {
            // 開き直したときは、前の Unloaded が次の Loaded より後に来ることがある (表示中なら戻さない)。
            if (!sub.IsLoaded)
            {
                ReturnOverflowItems(menu, sub);
            }
        };
        return sub;
    }

    /// <summary>隠したメニューの項目を「…」の中のサブメニューへ移す (表示されるとき)。</summary>
    private static void MoveIntoOverflow(MenuBarItem menu, MenuFlyoutSubItem sub)
    {
        if (sub.Items.Count > 0)
        {
            return;
        }

        List<MenuFlyoutItemBase> items = [.. menu.Items];
        menu.Items.Clear();
        foreach (MenuFlyoutItemBase item in items)
        {
            sub.Items.Add(item);
        }
    }

    /// <summary>サブメニューへ移した項目を元のメニューへ戻す (「…」が閉じたとき、メニューをメニューバーに戻したとき)。</summary>
    private static void ReturnOverflowItems(MenuBarItem menu, MenuFlyoutSubItem sub)
    {
        if (sub.Items.Count == 0)
        {
            return;
        }

        List<MenuFlyoutItemBase> items = [.. sub.Items];
        sub.Items.Clear();
        foreach (MenuFlyoutItemBase item in items)
        {
            menu.Items.Add(item);
        }
    }

#if HEX_TEST_HOOKS
    /// <summary>
    /// 「…」の状態 (テスト用の命令 menuOverflow)。populate が true なら、「…」の各サブメニューが表示されるときと同じく項目を移して
    /// AutomationId を集め、元に戻す。
    /// </summary>
    private System.Text.Json.Nodes.JsonObject TestMenuOverflow(System.Text.Json.Nodes.JsonObject request)
    {
        bool populate = request["populate"]?.GetValue<bool>() ?? false;
        var overflowed = new System.Text.Json.Nodes.JsonArray();
        foreach (MenuBarItem menu in _overflowedMenus)
        {
            MenuFlyoutSubItem sub = _overflowSubItems[menu];
            int itemCount = menu.Items.Count;
            var entry = new System.Text.Json.Nodes.JsonObject
            {
                ["id"] = AutomationProperties.GetAutomationId(menu),
                ["title"] = menu.Title,
                ["accessKey"] = menu.AccessKey,
                ["subId"] = AutomationProperties.GetAutomationId(sub),
                ["subText"] = sub.Text,
                ["subAccessKey"] = sub.AccessKey,
                ["subItemCount"] = sub.Items.Count,
                ["itemCount"] = itemCount,
            };
            if (populate)
            {
                MoveIntoOverflow(menu, sub);
                entry["items"] = new System.Text.Json.Nodes.JsonArray([.. sub.Items.Select(i => (System.Text.Json.Nodes.JsonNode?)AutomationProperties.GetAutomationId(i))]);
                ReturnOverflowItems(menu, sub);
            }

            overflowed.Add(entry);
        }

        return new System.Text.Json.Nodes.JsonObject
        {
            ["overflowVisible"] = MenuOverflow.Visibility == Visibility.Visible,
            ["accessKey"] = MenuOverflow.AccessKey,
            ["title"] = MenuOverflow.Title,
            ["width"] = MenuOverflow.ActualWidth,
            ["available"] = MenuBarAvailableWidth(),
            ["titleBarColumns"] = VisualTreeHelper.GetChildrenCount(AppTitleBar) > 0 && VisualTreeHelper.GetChild(AppTitleBar, 0) is Grid layoutRoot
                ? new System.Text.Json.Nodes.JsonArray([.. layoutRoot.ColumnDefinitions.Select(c => (System.Text.Json.Nodes.JsonNode?)c.ActualWidth)])
                : null,
            ["all"] = new System.Text.Json.Nodes.JsonArray([.. BarMenus.Where(IsXamlMenu).Select(m => (System.Text.Json.Nodes.JsonNode?)AutomationProperties.GetAutomationId(m))]),
            ["visible"] = new System.Text.Json.Nodes.JsonArray([.. BarMenus.Where(IsXamlMenu).Where(m => m.Visibility == Visibility.Visible)
                .Select(m => (System.Text.Json.Nodes.JsonNode?)AutomationProperties.GetAutomationId(m))]),
            ["overflowed"] = new System.Text.Json.Nodes.JsonArray([.. overflowed.Where(e => e!["id"]!.GetValue<string>() != "TestMenu").Select(e => e!.DeepClone())]),
        };

        // テスト用のメニュー (末尾に足す) は除く。
        static bool IsXamlMenu(MenuBarItem m) => AutomationProperties.GetAutomationId(m) != "TestMenu";
    }
#endif
}
