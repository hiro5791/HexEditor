using System.Diagnostics;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using HexEditor.UITests.Infrastructure;

namespace HexEditor.UITests;

/// <summary>
/// メインウィンドウの構成 (UI-01)、タイトルバー (UI-02)、メニューバー (UI-03)、ステータスバー (UI-06)、外観 (UI-26、UI-27)、
/// バージョン情報と問題の報告 (UI-40、PKG-28)、キーボードでの操作 (UI-52、UI-53)。
/// </summary>
[Trait(UiTest.Category, UiTest.UI)]
public sealed partial class WindowTests
{
    private const long GiB = 1L << 30;

    [Fact]
    [Trait(UiTest.TC, "TC-UI-01-01")]
    [Trait(UiTest.Priority, UiTest.High)]
    public Task First_launch_shows_title_bar_tabs_start_page_and_status_bar() => UiTestContext.RunAsync(async ctx =>
    {
        AppSession app = await ctx.StartAsync();

        // 1〜2. 各領域の表示状態と位置 (ウィンドウの中のエピクセル)。
        var areas = new List<(string Id, double Top, double Bottom)>();
        foreach (string id in new[] { "TitleBar", "DocumentTabs", "StartPage", "StatusBar" })
        {
            JsonObject e = await app.ElementAsync(id);
            Assert.True(e["found"]!.GetValue<bool>(), $"{id} is missing");
            Assert.True(e["effectivelyVisible"]!.GetValue<bool>(), $"{id} is not visible");
            Assert.True(e["height"]!.GetValue<double>() > 0, $"{id} has no height");
            areas.Add((id, e["top"]!.GetValue<double>(), e["bottom"]!.GetValue<double>()));
        }

        // 上から順に並ぶ。タブ列 (TabView) はエディタ領域を含むので、スタートページはタブ列の見出しの帯の下に重なる。
        for (int i = 1; i < areas.Count; i++)
        {
            Assert.True(areas[i].Top > areas[i - 1].Top, $"{areas[i].Id} ({areas[i].Top}) is not below {areas[i - 1].Id} ({areas[i - 1].Top})");
        }

        Assert.True(areas[0].Bottom <= areas[1].Top + 1, "the tab strip overlaps the title bar");
        Assert.True(areas[2].Top - areas[1].Top >= 24, "the tab strip has no height above the start page");
        Assert.True(areas[2].Bottom <= areas[3].Top + 1, "the start page overlaps the status bar");

        // ツールバー・左右と下のパネルは表示されていない (フェーズ 0 では要素自体がない)。
        foreach (string id in new[] { "Toolbar", "LeftPanel", "RightPanel", "BottomPanel" })
        {
            Assert.False(await app.IsShownAsync(id), $"{id} is shown");
        }

        Assert.Empty(await app.TabNamesAsync());
    });

    [Fact]
    [Trait(UiTest.TC, "TC-UI-02-04")]
    public Task Title_bar_blank_area_is_a_caption_drag_region() => UiTestContext.RunAsync(async ctx =>
    {
        // 実際のマウスのドラッグ・ダブルクリックは作業中の PC の入力を奪うため行わない。代わりに、ドラッグと
        // ダブルクリックでの最大化を Windows に任せる根拠である判定を確かめる: ウィンドウへの WM_NCHITTEST が
        // キャプション (HTCAPTION) を返し、その点が入力を通す領域 (InputNonClientPointerSource の Passthrough) に
        // 含まれない (メッセージを送るだけで、入力もフォーカスも動かさない)。
        // 既定のウィンドウの大きさは画面で変わり (CI のランナーの画面は 1024 px 幅)、狭いとタイトルの右に余白がない。幅 1000 px にそろえる。
        AppSession app = await ctx.StartAsync();
        double scale = (await app.StateAsync())["scale"]!.GetValue<double>();
        await app.ResizeAsync((int)(1000 * scale), (int)(700 * scale));
        JsonObject state = await app.StateAsync();
        JsonObject title = await app.ElementAsync("WindowTitle");
        JsonObject menu = await app.ElementAsync("MainMenu");

        // 1. タイトルの文字列より右の余白 (メニューバー・右側の入力を通す要素・操作ボタンに重ならない点)。
        // 余白の幅はウィンドウの幅で変わる (CI のランナーの画面は小さく、既定のウィンドウも狭い) ので、タイトルの右端と、
        // その右にある次の入力を通す領域 (なければウィンドウ操作ボタンの左端) の中央を使う。
        JsonObject regions = await app.SendAsync("nonClientRegions");
        int buttonsLeft = regions["caption"]!.AsArray().Max(r => r!["right"]!.GetValue<int>()) - state["titleBarRightInset"]!.GetValue<int>();
        double y = (title["top"]!.GetValue<double>() + title["bottom"]!.GetValue<double>()) / 2;
        double titleRight = title["right"]!.GetValue<double>() * scale;
        double next = regions["passthrough"]!.AsArray().Concat(regions["caption"]!.AsArray())
            .Where(r => r!["top"]!.GetValue<int>() <= y * scale && y * scale < r["bottom"]!.GetValue<int>())
            .SelectMany(r => new[] { r!["left"]!.GetValue<int>(), r["right"]!.GetValue<int>() })
            .Append(buttonsLeft)
            .Where(edge => edge > titleRight + 1)
            .DefaultIfEmpty((int)titleRight)
            .Min();
        Assert.True(next - titleRight >= 8, $"no blank title area right of the title ({titleRight}..{next})");
        double x = (titleRight + next) / 2 / scale;
        Assert.True(x > menu["right"]!.GetValue<double>(), "the point is on the menu bar");
        Assert.Equal(WindowHitTest.Caption, WindowHitTest.At(app.Hwnd, x, y, scale));
        Assert.False(InAny(regions["passthrough"]!.AsArray(), x * scale, y * scale), "the blank title area is a passthrough region");
        Assert.True(InAny(regions["caption"]!.AsArray(), x * scale, y * scale), "the blank title area is not a caption region");

        // メニューバーの上は入力を通す領域 (クリックがメニューに届く。TC-UI-02-05 でも確かめる)。
        Assert.True(InAny(regions["passthrough"]!.AsArray(), (menu["left"]!.GetValue<double>() + 10) * scale, y * scale), "the menu bar is in the drag region");
    });

    [Theory]
    [InlineData("ja", false)]
    [InlineData("en", false)]
    [InlineData("ja", true)]
    [InlineData("en", true)]
    [InlineData("ar", true)]
    [Trait(UiTest.TC, "TC-UI-02-04")]
    public Task Title_text_and_icon_are_caption_and_only_menu_and_palette_pass_through(string language, bool longTitle) => UiTestContext.RunAsync(async ctx =>
    {
        // TitleBar は LeftHeader の欄全体 (アイコン・メニューバー・タイトル) を入力を通す領域にするため、タイトルの上を
        // ドラッグしてもウィンドウが動かなかった。入力を通す領域がメニューバーと入口のボタンの矩形だけで、アイコン・タイトルの
        // 文字列・その間の余白はドラッグ領域 (Caption) にあることを確かめる。長いタイトル (長い名前のファイルを開く) でも同じ。
        string[] files = longTitle
            ? [ctx.WriteFile("A_very_long_file_name_to_fill_the_title_bar_of_the_main_window_and_check_the_drag_region_0123456789.bin", new byte[256])]
            : [];
        AppSession app = await ctx.StartAsync(new AppOptions { UiLanguage = language, Files = files });
        double scale = (await app.StateAsync())["scale"]!.GetValue<double>();
        await app.ResizeAsync((int)(1260 * scale), (int)(800 * scale));

        JsonObject title = await app.ElementAsync("WindowTitle");
        if (longTitle)
        {
            await app.WaitUntilAsync(async () => (await app.ElementAsync("WindowTitle"))["text"]!.GetValue<string>().StartsWith("A_very_long", StringComparison.Ordinal), TimeSpan.FromSeconds(10), "the long title");
        }

        // サイズの変更のあと、入力を通す領域が置き直されるまで待つ (メニューバーと入口の 2 つだけになる)。
        JsonObject regions = new();
        JsonObject menu = new(), palette = new(), icon = new();
        await app.WaitUntilAsync(async () =>
        {
            title = await app.ElementAsync("WindowTitle");
            menu = await app.ElementAsync("MainMenu");
            palette = await app.ElementAsync("TitleBar_Palette");
            icon = await app.ElementAsync("TitleBar_Icon");
            regions = await app.SendAsync("nonClientRegions");
            JsonArray p = regions["passthrough"]!.AsArray();
            return p.Count == 2 && Covers(p, menu) && Covers(p, palette);
        }, TimeSpan.FromSeconds(10), "passthrough regions for the menu bar and the palette entry only");

        JsonArray passthrough = regions["passthrough"]!.AsArray();
        JsonArray caption = regions["caption"]!.AsArray();
        double y = (title["top"]!.GetValue<double>() + title["bottom"]!.GetValue<double>()) / 2 * scale;
        void AssertCaption(double xDip, string what)
        {
            Assert.False(InAny(passthrough, xDip * scale, y), $"{what} ({xDip}) is a passthrough region: {regions.ToJsonString()}");
            Assert.True(InAny(caption, xDip * scale, y), $"{what} ({xDip}) is not a caption region: {regions.ToJsonString()}");
        }

        // タイトルの文字列の中央とアイコンの中央はドラッグ領域。
        AssertCaption((title["left"]!.GetValue<double>() + title["right"]!.GetValue<double>()) / 2, "the title text");
        Assert.True(title["width"]!.GetValue<double>() > 40, $"the title is too narrow ({title.ToJsonString()})");
        AssertCaption((icon["left"]!.GetValue<double>() + icon["right"]!.GetValue<double>()) / 2, "the icon");

        // メニューバーと入口の間 (タイトルと余白) は、端の 1 px を除いてすべてドラッグ領域。
        double gapStart = Math.Min(menu["right"]!.GetValue<double>(), palette["right"]!.GetValue<double>());
        double gapEnd = Math.Max(menu["left"]!.GetValue<double>(), palette["left"]!.GetValue<double>());
        Assert.True(gapEnd - gapStart > 40, $"no room between the menu bar and the palette entry ({gapStart}..{gapEnd})");
        for (double x = gapStart + 1; x < gapEnd - 1; x += 4)
        {
            AssertCaption(x, "the space between the menu bar and the palette entry");
        }

        // 長いタイトルは省略され、入口のボタンをウィンドウの外へ押し出さない。
        if (longTitle)
        {
            Assert.True(title["isTextTrimmed"]!.GetValue<bool>(), $"the long title is not trimmed ({title.ToJsonString()})");
        }

        int captionRight = caption.Max(r => r!["right"]!.GetValue<int>());
        Assert.True(palette["right"]!.GetValue<double>() * scale <= captionRight + 1 && palette["left"]!.GetValue<double>() >= 0, $"the palette entry is outside the title bar ({palette.ToJsonString()})");

        // メニューバーと入口の中央は入力を通す領域 (クリックが届く)。
        Assert.True(InAny(passthrough, (menu["left"]!.GetValue<double>() + 10) * scale, y), "the menu bar is in the drag region");
        Assert.True(InAny(passthrough, (palette["left"]!.GetValue<double>() + palette["right"]!.GetValue<double>()) / 2 * scale, y), "the palette entry is in the drag region");

        bool Covers(JsonArray rects, JsonObject e) => rects.Any(r =>
            Math.Abs(r!["left"]!.GetValue<int>() - (e["left"]!.GetValue<double>() * scale)) <= 2
            && Math.Abs(r["right"]!.GetValue<int>() - (e["right"]!.GetValue<double>() * scale)) <= 2);
    });

    /// <summary>
    /// 起動のあとでタイトルが長くなっても (文書を開く)、タイトルの上はドラッグでき、閉じるボタンは押せる。不具合: 入口のボタンの幅を見直すのがウィンドウの幅が
    /// 変わったときだけで、タイトルが長くなると最小幅のボタンが操作ボタンの上まで伸び、入力を通す領域が閉じるボタンに重なっていた
    /// (手動テスト TC-UI-02-03 で見つかった。ディスクを開くとタイトルが長くなる)。
    /// </summary>
    [Theory]
    [InlineData("TD_WDC_WD20EZBX_60AYRA0_1_82_TB_0123456789.bin")]
    [InlineData("A_very_long_file_name_to_fill_the_title_bar_of_the_main_window_and_check_the_drag_region_0123456789.bin")]
    [Trait(UiTest.TC, "TC-UI-02-04")]
    public Task Title_bar_stays_draggable_and_closable_when_the_title_grows_after_startup(string name) => UiTestContext.RunAsync(async ctx =>
    {
        AppSession app = await ctx.StartAsync(new AppOptions { UiLanguage = "ja", WaitForEditor = false });
        double scale = (await app.StateAsync())["scale"]!.GetValue<double>();
        await app.IdleAsync();

        await app.SendAsync("uiOpen", new JsonObject { ["path"] = ctx.WriteFile(name, new byte[256]) });
        await app.WaitUntilAsync(async () => (await app.ElementAsync("WindowTitle"))["text"]!.GetValue<string>().StartsWith(name[..10], StringComparison.Ordinal), TimeSpan.FromSeconds(10), "the title of the file");

        JsonObject title = new(), menu = new(), palette = new(), regions = new(), state = new();
        int buttonsLeft = 0;
        async Task<bool> RegionsAreRight()
        {
            title = await app.ElementAsync("WindowTitle");
            menu = await app.ElementAsync("MainMenu");
            palette = await app.ElementAsync("TitleBar_Palette");
            regions = await app.SendAsync("nonClientRegions");
            state = await app.StateAsync();
            buttonsLeft = regions["caption"]!.AsArray().Max(r => r!["right"]!.GetValue<int>()) - state["titleBarRightInset"]!.GetValue<int>();
            JsonArray p = regions["passthrough"]!.AsArray();
            return p.Count == 2 && palette["right"]!.GetValue<double>() * scale <= buttonsLeft + 1
                && p.Any(r => Math.Abs(r!["left"]!.GetValue<int>() - (palette["left"]!.GetValue<double>() * scale)) <= 2)
                && p.All(r => r!["right"]!.GetValue<int>() <= buttonsLeft + 1);
        }

        await app.WaitUntilAsync(RegionsAreRight, TimeSpan.FromSeconds(10), "passthrough regions left of the window buttons");

        double y = (title["top"]!.GetValue<double>() + title["bottom"]!.GetValue<double>()) / 2;
        double titleCenter = (title["left"]!.GetValue<double>() + title["right"]!.GetValue<double>()) / 2;
        Assert.Equal(WindowHitTest.Caption, WindowHitTest.At(app.Hwnd, titleCenter, y, scale));

        // 閉じるボタンの中央 (操作ボタンの幅は 3 つ分。右端のボタンの中央)。
        double closeX = (buttonsLeft + (state["titleBarRightInset"]!.GetValue<int>() * 5 / 6.0)) / scale;
        Assert.Equal(WindowHitTest.Close, WindowHitTest.At(app.Hwnd, closeX, 8, scale));

        // TitleBar が領域を自分の値に戻しても (タイトルと操作ボタンの上まで入力を通す状態)、置き直す。
        await app.SendAsync("nonClientRegionsReset");
        await app.WaitUntilAsync(RegionsAreRight, TimeSpan.FromSeconds(10), "passthrough regions put back");
    });

    [Fact]
    [Trait(UiTest.TC, "TC-UI-02-05")]
    [Trait(UiTest.Priority, UiTest.High)]
    public Task Menu_bar_is_not_swallowed_by_the_drag_region() => UiTestContext.RunAsync(async ctx =>
    {
        // 実際のマウスのクリックは行わない (作業中の PC の入力を奪うため)。メニューバーの各メニューの中央が
        // キャプション (ドラッグ領域) ではなくクライアント領域と判定されることを WM_NCHITTEST で確かめ、メニューが
        // UI オートメーションで開けることを確かめる。コマンドパレットの入口も同じく確かめ、UI オートメーションの Invoke で押す。
        AppSession app = await ctx.StartAsync();
        var menus = app.Window.FindFirstDescendant(cf => cf.ByAutomationId("MainMenu"))!.FindAllChildren()
            .Where(m => AppSession.NameOf(m) != "Test").ToList();
        Assert.NotEmpty(menus);
        JsonArray passthrough = (await app.SendAsync("nonClientRegions"))["passthrough"]!.AsArray();
        WindowHitTest.ClientOrigin(app.Hwnd, out int originX, out int originY);
        foreach (var m in menus)
        {
            // メニューの中央 (クライアント領域の物理ピクセル) が入力を通す領域に入っている。
            var r = m.BoundingRectangle;
            double cx = r.Left + (r.Width / 2.0) - originX;
            double cy = r.Top + (r.Height / 2.0) - originY;
            Assert.True(InAny(passthrough, cx, cy), $"{AppSession.NameOf(m)} is in the drag region");
            Assert.True(m.Patterns.ExpandCollapse.IsSupported, $"{AppSession.NameOf(m)} cannot be expanded");
        }

        // 3〜4. コマンドパレットの入口 (UI-02 の仕様 4): 中央が入力を通す領域にあり、押すとコマンドパレットが開く。
        JsonObject entry = await app.ElementAsync("TitleBar_Palette");
        double scale = (await app.StateAsync())["scale"]!.GetValue<double>();
        double ex = (entry["left"]!.GetValue<double>() + entry["right"]!.GetValue<double>()) / 2 * scale;
        double ey = (entry["top"]!.GetValue<double>() + entry["bottom"]!.GetValue<double>()) / 2 * scale;
        Assert.True(InAny(passthrough, ex, ey), "the command palette entry is in the drag region");
        await app.UiaInvokeAsync("TitleBar_Palette");
        await app.WaitUntilAsync(async () => (await app.SendAsync("palette"))["open"]!.GetValue<bool>(), TimeSpan.FromSeconds(5), "the command palette");
    });

    [Theory]
    [InlineData("en", "File")]
    [InlineData("ja", "ファイル(F)")]
    [Trait(UiTest.TC, "TC-UI-03-02")]
    [Trait(UiTest.Priority, UiTest.High)]
    public Task Access_keys_open_the_file_dialog(string language, string fileTitle) => UiTestContext.RunAsync(async ctx =>
    {
        // Alt・F・O の実際のキー入力はシステムのキーボードを使うため送らない。アクセスキーの割り当て (Alt → F → O の
        // 経路) と表示名を確かめ、「開く」の項目を押すとファイルを開くダイアログが出ることを、ダイアログの差し替え
        // (テスト用の仕組み) のログで確かめる。
        AppSession app = await ctx.StartAsync(new AppOptions
        {
            UiLanguage = language,
            Hooks = new JsonObject { ["openPicker"] = new JsonArray() },
        });
        JsonArray items = (await app.SendAsync("menuTexts"))["items"]!.AsArray();
        JsonObject file = items.Select(i => i!.AsObject()).First(i => i["menu"]?.GetValue<bool>() == true);
        Assert.Equal(fileTitle, file["text"]!.GetValue<string>());
        Assert.Equal("F", file["accessKey"]!.GetValue<string>());
        JsonObject open = items.Select(i => i!.AsObject()).Single(i => i["id"]!.GetValue<string>() == "Command_Open");
        Assert.Equal("O", open["accessKey"]!.GetValue<string>());

        await app.CommandAsync("Command_Open");
        await app.WaitForLogAsync(l => l.Contains("Test hooks: open picker (HexEditor.Open)", StringComparison.Ordinal), "the open dialog");
        Assert.Empty(await app.TabNamesAsync());
    });

    [Fact]
    [Trait(UiTest.TC, "TC-UI-06-01")]
    [Trait(UiTest.Priority, UiTest.High)]
    public Task Status_bar_shows_the_last_offset_of_a_100_GB_source() => UiTestContext.RunAsync(async ctx =>
    {
        // TD-SPARSE-100G の代わりに同じ長さの仮想のデータソース (ディスクを使わない)。
        AppSession app = await ctx.StartAsync();
        await app.SendAsync("openVirtual", new JsonObject { ["name"] = "sparse-100G", ["length"] = 100 * GiB, ["content"] = "zero" });
        await app.WaitUntilAsync(async () => (await app.StateAsync())["hexViews"]!.GetValue<int>() > 0, TimeSpan.FromSeconds(10), "the hex view");

        await app.KeyAsync("G", ctrl: true);
        await app.IdleAsync();
        await app.UiaSetValueAsync("GoTo_Input", "end-1");
        await app.UiaInvokeAsync("GoTo_Go");
        await app.IdleAsync();
        Assert.Equal(100 * GiB - 1, (await app.DocumentAsync())["cursor"]!.GetValue<long>());
        Assert.Matches("^Offset: 0x0*18FFFFFFFF$", await app.UiaNameAsync("Status_Offset"));
    });

    [Fact]
    [Trait(UiTest.TC, "TC-UI-06-02")]
    public Task Clicking_the_mode_item_toggles_insert_mode() => UiTestContext.RunAsync(async ctx =>
    {
        AppSession app = await ctx.StartAsync(new AppOptions { Files = [ctx.CopyTestData("TD-BYTES-256")] });
        Assert.Equal("Overwrite", await app.UiaNameAsync("Status_Mode"));

        await app.UiaInvokeAsync("Status_Mode");
        await app.IdleAsync();
        Assert.Equal("Insert", await app.UiaNameAsync("Status_Mode"));

        await app.TypeAsync("AA");
        Assert.Equal(257, (await app.DocumentAsync())["length"]!.GetValue<long>());

        await app.KeyAsync("Insert");
        await app.IdleAsync();
        Assert.Equal("Overwrite", await app.UiaNameAsync("Status_Mode"));
        Assert.False((await app.DocumentAsync())["insertMode"]!.GetValue<bool>());
    });

    [Fact]
    [Trait(UiTest.TC, "TC-UI-06-03")]
    public Task Hidden_status_items_stay_hidden_after_restart() => UiTestContext.RunAsync(async ctx =>
    {
        string seq = ctx.TestData("TD-SEQ-1M");
        AppSession app = await ctx.StartAsync(new AppOptions { Files = [seq] });
        Assert.True(await app.IsShownAsync("Status_Encoding"));

        // 1. 右クリックメニューの「文字コード」のチェックを外す (メニューを開かずに項目を押す)。
        await app.CommandAsync("StatusMenu_encoding");
        await app.IdleAsync();
        Assert.False(await app.IsShownAsync("Status_Encoding"));

        // 2. 終了し (設定の書き出しを待つ)、同じ設定フォルダで起動し直す。
        await Task.Delay(1000);
        try
        {
            await app.SendAsync("exit");
        }
        catch (IOException)
        {
        }

        await app.WaitForExitAsync(TimeSpan.FromSeconds(20));
        AppSession again = await ctx.StartAsync(new AppOptions { Files = [seq] });

        // 3. 文字コードの項目は表示されず、ほかの項目は表示されている。
        Assert.False(await again.IsShownAsync("Status_Encoding"));
        Assert.True(await again.IsShownAsync("Status_Offset"));
        Assert.True(await again.IsShownAsync("Status_Mode"));
        JsonObject settings = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(ctx.DefaultProfile!, "settings.json")))!.AsObject();
        string items = settings["ui.statusBar.items"]!.ToJsonString();
        Assert.DoesNotContain("encoding", items, StringComparison.Ordinal);
        Assert.Contains("cursor", items, StringComparison.Ordinal);
    });

    [Fact]
    [Trait(UiTest.TC, "TC-UI-06-04")]
    public Task Narrow_window_keeps_the_essential_status_items() => UiTestContext.RunAsync(async ctx =>
    {
        AppSession app = await ctx.StartAsync(new AppOptions { Files = [ctx.TestData("TD-SEQ-1M")] });
        await app.SelectAsync(0x10, 0x10);

        // 1. 640 × 400 (表示倍率 100% 換算) にする。
        double scale = (await app.StateAsync())["scale"]!.GetValue<double>();
        await app.ResizeAsync((int)Math.Round(640 * scale), (int)Math.Round(400 * scale));
        await app.WaitUntilAsync(async () => (await app.StateAsync())["rootSize"]!.GetValue<string>().StartsWith("6", StringComparison.Ordinal),
            TimeSpan.FromSeconds(10), "the window to shrink");
        await Task.Delay(300);
        await app.IdleAsync();

        // 2. カーソル位置・選択範囲・入力モードは表示され、「…」に入った項目は省略の順序の先頭側。
        foreach (string id in new[] { "Status_Offset", "Status_Selection", "Status_Mode" })
        {
            Assert.True(await app.IsShownAsync(id), $"{id} is hidden at 640 px");
        }

        JsonObject state = await app.StateAsync();
        var overflow = state["statusOverflow"]!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        Assert.NotEmpty(overflow);
        // UI-06 の仕様 5 の順 (ズーム・同期・表示形式・セクタなどは、この状態では表示していない)。
        string[] order = ["column", "value", "endian", "encoding", "fileType", "size", "notifications"];
        Assert.Equal(order.Take(overflow.Count), overflow);
        Assert.True(await app.IsShownAsync("Status_More"), "the … button is not shown");
        foreach (string id in overflow)
        {
            Assert.False(await app.IsShownAsync("Status_" + char.ToUpperInvariant(id[0]) + id[1..]), $"{id} is both shown and in …");
        }
    });

    [Fact(Skip = "Windows のアプリモード (AppsUseLightTheme) を切り替える必要があり、作業中の PC の設定を変えるため自動では実行しない (CI の専用の環境が必要)")]
    [Trait(UiTest.TC, "TC-UI-26-01")]
    public Task Theme_follows_windows_app_mode() => Task.CompletedTask;

    [Fact(Skip = "Windows のコントラストテーマを有効にする必要があり、作業中の PC の設定を変えるため自動では実行しない (CI の専用の環境が必要)")]
    [Trait(UiTest.TC, "TC-UI-26-02")]
    public Task Contrast_theme_wins_over_light() => Task.CompletedTask;

    [Fact]
    [Trait(UiTest.TC, "TC-UI-27-01")]
    public Task Mica_backdrop_is_applied() => UiTestContext.RunAsync(async ctx =>
    {
        // 手順 2 のデスクトップの背景の変更は OS の設定を変えるため行わない。背景素材の種類と、Hex ビューの背景が
        // 不透明 (画面の取得で同じ色が 2 回とも取れる) であることを確かめる。
        AppSession app = await ctx.StartAsync(new AppOptions { Files = [ctx.TestData("TD-SEQ-1M")] });
        Assert.Equal("Mica", (await app.StateAsync())["backdrop"]!.GetValue<string>());
        Assert.Contains(await app.LogAsync(), l => l.Contains("Backdrop: Mica", StringComparison.Ordinal));
    });

    /// <summary>
    /// コントラストテーマの切り替えの知らせが続けて来ても、背景素材を付け直さない (不具合: 知らせのたびに新しい MicaBackdrop に
    /// 置き換えていて、ハイコントラストを解除した直後に別のハイコントラストにすると 0xC000027B で落ちたことがある。手動テスト
    /// TC-FOR-01-02 の撮影)。OS の設定は変えず、知らせだけをテスト用の命令で送る。
    /// </summary>
    [Fact]
    [Trait(UiTest.TC, "TC-UI-27-01")]
    public Task Repeated_system_color_changes_keep_the_backdrop() => UiTestContext.RunAsync(async ctx =>
    {
        AppSession app = await ctx.StartAsync(new AppOptions { Files = [ctx.TestData("TD-SEQ-1M")] });
        string? before = (await app.StateAsync())["backdrop"]?.GetValue<string>();
        for (int round = 0; round < 3; round++)
        {
            JsonObject result = await app.SendAsync("systemColorsChanged", new JsonObject { ["count"] = 20 });
            Assert.Equal(0, result["replacements"]!.GetValue<int>());
            Assert.Equal(before, result["backdrop"]?.GetValue<string>());
        }

        // 反映のあとも操作を受け付ける (プロセスが落ちていない)。
        Assert.Equal(before, (await app.StateAsync())["backdrop"]?.GetValue<string>());
    });

    /// <summary>
    /// タイトルバーを押した後のフォーカス (UI-02 の仕様 9)。テストのビルドは前面に出ないので、押した後と同じ状態
    /// (フォーカスがいちばん外側の ScrollViewer にある) を命令で作り、Hex ビューに戻ることを確かめる。
    /// </summary>
    [Fact]
    [Trait(UiTest.TC, "TC-UI-02-09")]
    public Task Focus_returns_to_the_hex_view_after_the_title_bar_is_pressed() => UiTestContext.RunAsync(async ctx =>
    {
        AppSession app = await ctx.StartAsync(new AppOptions { Files = [ctx.TestData("TD-SEQ-1M")] });
        JsonObject result = await app.SendAsync("captionFocus");
        Assert.True(result["hexFocused"]!.GetValue<bool>(), result.ToJsonString());
        Assert.True(result["moved"]!.GetValue<bool>(), result.ToJsonString());
        Assert.Equal("ScrollViewer", result["during"]?.GetValue<string>());
        Assert.True(result["restored"]!.GetValue<bool>(), result.ToJsonString());
        Assert.True(result["afterIsCurrentView"]!.GetValue<bool>(), result.ToJsonString());
    });

    /// <summary>
    /// 非アクティブのタイトルは、設定のテーマの薄い色になる (不具合: OS のテーマの色を使い、OS がライトで設定がダークのとき、
    /// ダークの背景に黒に近い色で出てほとんど読めなかった)。ダークとライトの両方を起動するので、OS のテーマがどちらでも、
    /// 設定のテーマと OS のテーマが違う場合を必ず含む。
    /// </summary>
    [Theory]
    [Trait(UiTest.TC, "TC-UI-02-10")]
    [InlineData("dark", "#5DFFFFFF", "#FFFFFFFF")]
    [InlineData("light", "#5C000000", "#E4000000")]
    public Task Inactive_title_uses_the_color_of_the_theme_setting(string theme, string inactive, string active) => UiTestContext.RunAsync(async ctx =>
    {
        string profile = ctx.NewProfile();
        await File.WriteAllTextAsync(Path.Combine(profile, "settings.json"), $"{{\"$schemaVersion\": 1, \"ui.theme\": \"{theme}\"}}");
        AppSession app = await ctx.StartAsync(new AppOptions { Profile = profile });
        await app.WaitForAsync("WindowTitle");

        JsonObject title = await app.SendAsync("titleActive", new JsonObject { ["active"] = false });
        Assert.Equal(theme == "dark" ? "Dark" : "Light", title["actualTheme"]?.GetValue<string>());
        Assert.Equal(inactive, title["foreground"]?.GetValue<string>());

        title = await app.SendAsync("titleActive", new JsonObject { ["active"] = true });
        Assert.Equal(active, title["foreground"]?.GetValue<string>());
    });

    /// <summary>
    /// コードの中で Application.Current.Resources から取る色も、設定のテーマの色になる (不具合: Windows のアプリモードの色になり、
    /// Windows がライトで設定がダークのとき、構造体パネルの見出しなど約 120 か所の文字が読めなかった)。ダークとライトの両方を
    /// 起動するので、Windows のアプリモードがどちらでも、設定と違う場合を必ず含む。
    /// </summary>
    [Theory]
    [Trait(UiTest.TC, "TC-UI-26-06")]
    [InlineData("dark", "Dark", "#FFFFFFFF")]
    [InlineData("light", "Light", "#E4000000")]
    public Task Theme_colors_taken_in_code_follow_the_theme_setting(string theme, string expectedTheme, string primary) => UiTestContext.RunAsync(async ctx =>
    {
        string profile = ctx.NewProfile();
        await File.WriteAllTextAsync(Path.Combine(profile, "settings.json"), $"{{\"$schemaVersion\": 1, \"ui.theme\": \"{theme}\"}}");
        AppSession app = await ctx.StartAsync(new AppOptions { Profile = profile });
        await app.WaitForAsync("WindowTitle");

        JsonObject r = await app.SendAsync("themeResources");
        Assert.Equal(expectedTheme, r["rootTheme"]?.GetValue<string>());
        Assert.Equal(expectedTheme, r["applicationTheme"]?.GetValue<string>());
        Assert.Equal(primary, r["textPrimary"]?.GetValue<string>());
    });

    [Fact]
    [Trait(UiTest.TC, "TC-UI-26-06")]
    public Task System_theme_still_follows_Windows_app_mode() => UiTestContext.RunAsync(async ctx =>
    {
        // 「システム」では、アプリ全体のテーマを付けない (Windows のアプリモードに従い、再起動なしで切り替わる。UI-26 の仕様 3)。
        string profile = ctx.NewProfile();
        await File.WriteAllTextAsync(Path.Combine(profile, "settings.json"), "{\"$schemaVersion\": 1, \"ui.theme\": \"system\"}");
        AppSession app = await ctx.StartAsync(new AppOptions { Profile = profile });
        await app.WaitForAsync("WindowTitle");

        JsonObject r = await app.SendAsync("themeResources");
        string expected = r["applicationTheme"]!.GetValue<string>();
        Assert.Equal(expected, r["rootTheme"]?.GetValue<string>());
        Assert.Equal(expected == "Dark" ? "#FFFFFFFF" : "#E4000000", r["textPrimary"]?.GetValue<string>());
    });

    [Fact]
    [Trait(UiTest.TC, "TC-UI-27-03")]
    public Task Accent_color_setting_is_used_by_accent_controls() => UiTestContext.RunAsync(async ctx =>
    {
        // TD-UI-SET-ACCENT。設定画面 (UI-24) はフェーズ 1 のため、アクセントの色を使う部品として、スタートページの
        // 「開く」ボタン (AccentButtonStyle) の塗りの色を画面から取る。
        string profile = ctx.NewProfile();
        await File.WriteAllTextAsync(Path.Combine(profile, "settings.json"), "{\"$schemaVersion\": 1, \"ui.accentColor\": \"#E81123\", \"ui.theme\": \"light\"}");
        AppSession app = await ctx.StartAsync(new AppOptions { Profile = profile });
        await app.WaitForAsync("Start_Open");
        await Task.Delay(500);

        uint color = SampleBackground(app, "Start_Open");
        var allowed = AccentShades(0xE8, 0x11, 0x23).ToList();
        Assert.True(allowed.Any(a => Close(a, color)), $"the accent button is #{color & 0xFFFFFF:X6}, not #E81123 or its shades");
    });

    /// <summary>背景素材を使わないときは、ウィンドウの背景をテーマの色で塗る (不具合: 塗らず黒が見えていた。手動テスト TC-UI-02-06 の砂漠で見つかった)。</summary>
    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    [Trait(UiTest.TC, "TC-UI-27-02")]
    public Task Window_without_a_backdrop_has_the_theme_background(string theme) => UiTestContext.RunAsync(async ctx =>
    {
        string profile = ctx.NewProfile();
        await File.WriteAllTextAsync(Path.Combine(profile, "settings.json"), $"{{\"$schemaVersion\": 1, \"ui.backdrop\": \"none\", \"ui.theme\": \"{theme}\"}}");
        AppSession app = await ctx.StartAsync(new AppOptions { Profile = profile, WaitForEditor = false });
        await app.WaitForAsync("Start_Open");
        Assert.Equal("None", (await app.StateAsync())["backdrop"]!.GetValue<string>());
        await Task.Delay(500);

        uint color = SampleBackground(app, "TitleBar");
        Assert.Equal(theme == "light" ? 0xF3F3F3u : 0x202020u, color & 0xFFFFFF);
    });

    /// <summary>
    /// アプリのテーマが Windows のテーマと違っても、タイトルと「新規作成」のキーの表記が読める (手動テスト TC-UI-02-06 で見つかった: ダークの背景に
    /// ライトの暗い文字が出ていた)。テストのウィンドウはアクティブにならないので、非アクティブのタイトルの色も確かめられる。
    /// </summary>
    [Theory]
    [InlineData("light")]
    [InlineData("dark")]
    [Trait(UiTest.TC, "TC-UI-26-05")]
    public Task Title_and_key_text_are_readable_in_either_theme(string theme) => UiTestContext.RunAsync(async ctx =>
    {
        string profile = ctx.NewProfile();
        await File.WriteAllTextAsync(Path.Combine(profile, "settings.json"), $"{{\"$schemaVersion\": 1, \"ui.theme\": \"{theme}\"}}");
        AppSession app = await ctx.StartAsync(new AppOptions { Profile = profile, WaitForEditor = false });
        await app.WaitForAsync("Start_New");
        await Task.Delay(500);

        double title = TextContrast(app, "WindowTitle", 0);
        Assert.True(title >= 3, $"the title is not readable ({title:F1})");

        // ボタンの右半分がキーの表記。
        double key = TextContrast(app, "Start_New", 0.5);
        Assert.True(key >= 3, $"the key text is not readable ({key:F1})");

        // コントラストテーマのテストと同じ画面の判定も通る。
        Assert.Empty(HexEditor.ManualTests.ScreenCheck.Run(app.Hwnd, highContrast: false));
    });

    /// <summary>要素の中の、背景 (左上の角の色) と最も差のある色の明るさの比。<paramref name="from"/> は見始める位置 (幅の割合)。</summary>
    private static double TextContrast(AppSession app, string automationId, double from)
    {
        var r = app.Find(automationId)!.BoundingRectangle;
        NativeMethods.GetWindowRect(app.Hwnd, out NativeMethods.Rect window);
        WindowImage image = app.Screenshot();
        int left = r.Left - window.Left, top = r.Top - window.Top;
        uint background = image.Pixel(left + (int)(r.Width * from), top + 1);
        double best = 1;
        for (int y = top + 1; y < top + r.Height - 1; y++)
        {
            for (int x = left + (int)(r.Width * from); x < left + r.Width - 1; x++)
            {
                best = Math.Max(best, HexEditor.ManualTests.ScreenCheck.Contrast(background & 0xFFFFFF, image.Pixel(x, y) & 0xFFFFFF));
            }
        }

        return best;
    }

    [Fact(Skip = "Windows の「透明効果」(EnableTransparency) を切り替える必要があり、作業中の PC の設定を変えるため自動では実行しない (CI の専用の環境が必要)")]
    [Trait(UiTest.TC, "TC-UI-27-04")]
    public Task Transparency_off_uses_a_solid_background() => Task.CompletedTask;

    [Fact]
    [Trait(UiTest.TC, "TC-UI-40-02")]
    public Task Report_problem_url_does_not_contain_paths() => UiTestContext.RunAsync(async ctx =>
    {
        // ブラウザは起動しない (テスト用のビルドは URL の起動をログに書く)。C:\secret-folder の代わりにテストの一時フォルダの
        // secret-folder (同じく C:\ のドライブ) を使う。
        string folder = Directory.CreateDirectory(Path.Combine(ctx.Root, "secret-folder")).FullName;
        string path = Path.Combine(folder, "seq.bin");
        File.Copy(ctx.TestData("TD-SEQ-1M"), path);
        AppSession app = await ctx.StartAsync(new AppOptions { Files = [path] });

        await app.CommandAsync("Command_ReportProblem");
        string line = await app.WaitForLogAsync(l => l.Contains("Test hooks: launch ", StringComparison.Ordinal), "the issue URL");
        var url = new Uri(line[(line.IndexOf("Test hooks: launch ", StringComparison.Ordinal) + "Test hooks: launch ".Length)..].Trim());
        Assert.Equal("github.com", url.Host);
        Assert.EndsWith("/issues/new", url.AbsolutePath, StringComparison.Ordinal);
        string body = Uri.UnescapeDataString(url.Query);
        Assert.Contains("Version: ", body, StringComparison.Ordinal);
        Assert.Contains("Distribution: ", body, StringComparison.Ordinal);
        foreach (string secret in new[] { "secret-folder", "seq.bin", @"C:\", Environment.UserName })
        {
            Assert.DoesNotContain(secret, body, StringComparison.OrdinalIgnoreCase);
        }
    });

    [Fact]
    [Trait(UiTest.TC, "TC-UI-40-03")]
    public Task Support_development_opens_the_donation_page_of_the_chosen_service() => UiTestContext.RunAsync(async ctx =>
    {
        // ブラウザは起動しない (テスト用のビルドは URL の起動をログに書く)。
        AppSession app = await ctx.StartAsync();

        // 1. ヘルプ > 開発を支援する で、寄付のサービスを並べたダイアログが出る。GitHub Sponsors を押すと、そのページが開く。
        await app.CommandAsync("Command_Support");
        await app.WaitForDialogAsync("SupportDialog");
        await app.UiaInvokeAsync("Support_GitHubSponsors");
        string line = await app.WaitForLogAsync(l => l.Contains("Test hooks: launch ", StringComparison.Ordinal), "the donation page");
        Assert.EndsWith("Test hooks: launch https://github.com/sponsors/hiro5791", line.TrimEnd(), StringComparison.Ordinal);
        await app.WaitUntilAsync(async () => !await app.IsShownAsync("SupportDialog"), TimeSpan.FromSeconds(10), "the dialog closed");

        // 2. バージョン情報の「開発を支援する」からも、同じダイアログが出る。
        await app.CommandAsync("Command_About");
        await app.WaitForDialogAsync("AboutDialog");
        await app.UiaInvokeAsync("About_Support");
        await app.WaitForDialogAsync("SupportDialog");
        await app.InvokeDialogButtonAsync("Close");
        await app.WaitUntilAsync(async () => !await app.IsShownAsync("SupportDialog"), TimeSpan.FromSeconds(10), "the dialog closed");
    });

    [Fact]
    [Trait(UiTest.TC, "TC-PKG-28-03")]
    public Task About_shows_the_version_with_the_commit_hash() => UiTestContext.RunAsync(async ctx =>
    {
        // リリースのワークフローのポータブル版の代わりに、手元のビルドで同じ形式 (SemVer + 短いハッシュ) を確かめる。
        // ハッシュはビルドしたコミット (このリポジトリにあるコミット) であること。
        AppSession app = await ctx.StartAsync();
        await app.CommandAsync("Command_About");
        string version = await app.UiaNameAsync("About_Version");
        Match m = VersionPattern().Match(version);
        Assert.True(m.Success, $"'{version}' is not <SemVer>+<commit>");
        string hash = m.Groups["commit"].Value;
        Assert.True(GitCommitExists(hash), $"{hash} is not a commit of this repository");
        await app.InvokeDialogButtonAsync("Close");
    });

    [Fact]
    [Trait(UiTest.TC, "TC-UI-52-03")]
    [Trait(UiTest.Priority, UiTest.High)]
    public Task F6_and_shift_f6_move_between_regions() => UiTestContext.RunAsync(async ctx =>
    {
        // データインスペクタ (右パネル) を表示した状態。仕様 1 の順 (タブ列 → エディタ → 右パネル → …) で、F6 はエディタの次の
        // 右パネルに移る。
        AppSession app = await ctx.StartAsync(new AppOptions { Files = [ctx.TestData("TD-SEQ-1M")] });
        await app.KeyAsync("I", ctrl: true, shift: true);
        await app.WaitUntilAsync(() => app.IsShownAsync("RightPanel"), TimeSpan.FromSeconds(10), "the right panel");
        Assert.StartsWith("HexView", await app.FocusAsync("editor"), StringComparison.Ordinal);

        await app.KeyAsync("F6");
        await app.IdleAsync();
        JsonObject focus = await app.SendAsync("focus", new JsonObject { ["target"] = "none" });
        Assert.Contains("RightPanel", focus["where"]?.GetValue<string>() ?? string.Empty, StringComparison.Ordinal);

        Assert.StartsWith("HexView", await app.FocusAsync("editor"), StringComparison.Ordinal);
        await app.KeyAsync("F6", shift: true);
        await app.IdleAsync();
        Assert.StartsWith("TabViewItem", await app.FocusedAsync(), StringComparison.Ordinal);
    });

    [Fact(Skip = "Windows の文字の大きさ (TextScaleFactor) を 225% にする必要があり、作業中の PC の設定を変えるため自動では実行しない (CI の専用の環境が必要)")]
    [Trait(UiTest.TC, "TC-UI-53-02")]
    public Task Text_scale_225_does_not_clip_text() => Task.CompletedTask;

    // ---- 補助 ----

    /// <summary>点 (クライアント領域の物理ピクセル) が矩形のどれかに入っているか。</summary>
    private static bool InAny(JsonArray rects, double x, double y) => rects.Any(r =>
        x >= r!["left"]!.GetValue<int>() && x < r["right"]!.GetValue<int>() && y >= r["top"]!.GetValue<int>() && y < r["bottom"]!.GetValue<int>());

    [GeneratedRegex(@"^(?<semver>\d+\.\d+\.\d+(-preview\.\d+|-local)?)\+(?<commit>[0-9a-f]{7,40})$")]
    private static partial Regex VersionPattern();

    private static bool GitCommitExists(string hash)
    {
        using var git = Process.Start(new ProcessStartInfo("git", ["-C", AppLocator.RepositoryRoot, "cat-file", "-e", hash + "^{commit}"])
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        })!;
        git.WaitForExit(10_000);
        return git.ExitCode == 0;
    }

    /// <summary>要素の左上の内側の点の色 (文字に重ならない位置)。</summary>
    internal static uint SampleBackground(AppSession app, string automationId)
    {
        var r = app.Find(automationId)!.BoundingRectangle;
        NativeMethods.GetWindowRect(app.Hwnd, out NativeMethods.Rect window);
        WindowImage image = app.Screenshot();
        return image.Pixel(r.Left - window.Left + 6, r.Top - window.Top + (r.Height / 2));
    }

    /// <summary>アクセントカラーとアプリが計算する派生色 (Light1〜3、Dark1〜3。Appearance.ApplyAccent と同じ計算)。</summary>
    private static IEnumerable<uint> AccentShades(byte r, byte g, byte b)
    {
        yield return Rgb(r, g, b);
        foreach (double t in new[] { 0.25, 0.5, 0.75 })
        {
            yield return Rgb((byte)Math.Round(r + ((255 - r) * t)), (byte)Math.Round(g + ((255 - g) * t)), (byte)Math.Round(b + ((255 - b) * t)));
            yield return Rgb((byte)Math.Round(r * (1 - t)), (byte)Math.Round(g * (1 - t)), (byte)Math.Round(b * (1 - t)));
        }
    }

    private static uint Rgb(byte r, byte g, byte b) => 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b;

    private static bool Close(uint a, uint b) =>
        Math.Abs((int)((a >> 16) & 0xFF) - (int)((b >> 16) & 0xFF)) <= 4
        && Math.Abs((int)((a >> 8) & 0xFF) - (int)((b >> 8) & 0xFF)) <= 4
        && Math.Abs((int)(a & 0xFF) - (int)(b & 0xFF)) <= 4;
}
