using System.Text.Json.Nodes;
using HexEditor.UITests.Infrastructure;

namespace HexEditor.UITests;

/// <summary>
/// 狭いウィンドウのメニューバー (UI-03 の仕様 8): 入りきらない末尾のメニューを「…」のメニューに移し、メニューバーがウィンドウ操作ボタンの下に
/// 重ならず、コマンドパレットの入口が見えたままになる。不具合: 日本語表示で幅 800 px にすると、最小化・最大化・閉じるのボタンが「ヘルプ(H)」の上に
/// 描かれ、入口が消えていた (手動テストで見つかった)。
/// <para>
/// 環境変数 HEXEDITOR_MENU_CAPTURE に出力先のフォルダを指定すると、幅 800 px の画面 (PrintWindow) を menu-overflow-ja-800.png に保存する。
/// </para>
/// </summary>
[Trait(UiTest.Category, UiTest.UI)]
public sealed class MenuOverflowTests
{
    public const string CaptureVariable = "HEXEDITOR_MENU_CAPTURE";

    [Fact]
    [Trait(UiTest.TC, "TC-UI-03-06")]
    [Trait(UiTest.Priority, UiTest.High)]
    public Task Narrow_window_moves_trailing_menus_into_the_overflow_menu() => UiTestContext.RunAsync(async ctx =>
    {
        AppSession app = await ctx.StartAsync(new AppOptions { UiLanguage = "ja", Hooks = new JsonObject { ["openPicker"] = new JsonArray() } });
        double scale = (await app.StateAsync())["scale"]!.GetValue<double>();

        // 1. 幅 800 × 高さ 520 (表示倍率 100% 換算) にする。
        await app.ResizeAsync((int)Math.Round(800 * scale), (int)Math.Round(520 * scale));

        // 2〜3. メニューバーの右端が操作ボタンの左端より左にあり、入口がその間に見えている (置き直しが終わるまで待つ)。
        Geometry g = default;
        try
        {
            await app.WaitUntilAsync(async () => (g = await GeometryAsync(app, scale)).MenuRight <= g.PaletteLeft && g.PaletteRight <= g.ButtonsLeft + 1,
                TimeSpan.FromSeconds(10), "the menu bar and the palette entry left of the window buttons");
        }
        finally
        {
            await CaptureAsync(app, "menu-overflow-ja-800.png");
        }

        Assert.True(g.MenuRight <= g.ButtonsLeft, $"the menu bar ({g.MenuRight}) reaches under the window buttons ({g.ButtonsLeft})");
        JsonObject palette = await app.ElementAsync("TitleBar_Palette");
        Assert.True(palette["effectivelyVisible"]!.GetValue<bool>() && palette["width"]!.GetValue<double>() > 0, $"the palette entry is not visible ({palette.ToJsonString()})");

        // 入力を通す領域 (メニューバーと入口) も操作ボタンにかからない。
        JsonObject regions = await app.SendAsync("nonClientRegions");
        Assert.All(regions["passthrough"]!.AsArray(), r => Assert.True(r!["right"]!.GetValue<int>() <= g.ButtonsLeft + 1, $"a passthrough region reaches the window buttons: {regions.ToJsonString()}"));

        // 4. 末尾のメニューが「…」に移り、ファイル(F) は残る。「…」にはアクセスキーがあり、移したメニューは同じ名前・アクセスキー・項目を持つ。
        JsonObject overflow = await app.SendAsync("menuOverflow", new JsonObject { ["populate"] = true });
        Assert.True(overflow["overflowVisible"]!.GetValue<bool>(), overflow.ToJsonString());
        Assert.False(string.IsNullOrEmpty(overflow["accessKey"]?.GetValue<string>()), "the overflow menu has no access key");
        string[] visible = [.. overflow["visible"]!.AsArray().Select(v => v!.GetValue<string>())];
        JsonObject[] moved = [.. overflow["overflowed"]!.AsArray().Select(m => m!.AsObject())];
        Assert.Equal("Menu_File", visible[0]);
        Assert.Contains(moved, m => m["id"]!.GetValue<string>() == "Menu_Help");
        Assert.Equal(overflow["all"]!.AsArray().Select(v => v!.GetValue<string>()), visible.Concat(moved.Select(m => m["id"]!.GetValue<string>())));
        foreach (JsonObject m in moved)
        {
            Assert.Equal(m["title"]!.GetValue<string>(), m["subText"]!.GetValue<string>());
            Assert.Equal(m["accessKey"]!.GetValue<string>(), m["subAccessKey"]!.GetValue<string>());
            Assert.True(m["items"]!.AsArray().Count > 0, $"{m["id"]} has no items in the overflow menu");
            Assert.Equal(m["itemCount"]!.GetValue<int>(), m["items"]!.AsArray().Count);
        }

        Assert.Contains(moved.Single(m => m["id"]!.GetValue<string>() == "Menu_Help")["items"]!.AsArray(), i => i!.GetValue<string>() == "Command_About");

        // 項目は「…」を閉じると元のメニューに戻る (コマンドの実行・テストの命令は元のメニューから項目を探す)。
        JsonObject after = await app.SendAsync("menuOverflow");
        Assert.All(after["overflowed"]!.AsArray(), m => Assert.Equal(0, m!["subItemCount"]!.GetValue<int>()));

        // UI オートメーションでも「…」が見え、展開でき、アクセスキーを持つ。移したメニューは見えない。
        var bar = app.Window.FindFirstDescendant(cf => cf.ByAutomationId("MainMenu"))!;
        var more = bar.FindFirstChild(cf => cf.ByAutomationId("Menu_More"));
        Assert.NotNull(more);
        Assert.True(more.Patterns.ExpandCollapse.IsSupported, "the overflow menu cannot be expanded");
        Assert.False(string.IsNullOrEmpty(more.Properties.AccessKey.ValueOrDefault), "the overflow menu has no access key (UI Automation)");
        Assert.Null(bar.FindFirstChild(cf => cf.ByAutomationId("Menu_Help")));

        // 5. Alt → F → O の経路 (ファイル(F) と 開く(O)) は変わらず、「開く」でファイルを開くダイアログが出る。
        JsonArray items = (await app.SendAsync("menuTexts"))["items"]!.AsArray();
        JsonObject file = items.Select(i => i!.AsObject()).First(i => i["menu"]?.GetValue<bool>() == true);
        Assert.Equal("F", file["accessKey"]!.GetValue<string>());
        Assert.Equal("O", items.Select(i => i!.AsObject()).Single(i => i["id"]!.GetValue<string>() == "Command_Open")["accessKey"]!.GetValue<string>());
        await app.CommandAsync("Command_Open");
        await app.WaitForLogAsync(l => l.Contains("Test hooks: open picker (HexEditor.Open)", StringComparison.Ordinal), "the open dialog");

        // 6. 広いウィンドウでは、すべてのメニューが並び、「…」は出ない。
        await app.ResizeAsync((int)Math.Round(1900 * scale), (int)Math.Round(800 * scale));
        await app.WaitUntilAsync(async () => !(overflow = await app.SendAsync("menuOverflow"))["overflowVisible"]!.GetValue<bool>(),
            TimeSpan.FromSeconds(10), "all menus on the menu bar");
        Assert.Empty(overflow["overflowed"]!.AsArray());
        Assert.Equal(overflow["all"]!.AsArray().Select(v => v!.GetValue<string>()), overflow["visible"]!.AsArray().Select(v => v!.GetValue<string>()));
        Assert.Null(bar.FindFirstChild(cf => cf.ByAutomationId("Menu_More")));
        Assert.NotNull(bar.FindFirstChild(cf => cf.ByAutomationId("Menu_Help")));
        g = await GeometryAsync(app, scale);
        Assert.True(g.MenuRight <= g.PaletteLeft && g.PaletteRight <= g.ButtonsLeft + 1, $"wide window: {g}");

        // 7. 最小幅 (640) でも、ファイル(F) と「…」と入口が操作ボタンの左に入る。
        await app.ResizeAsync((int)Math.Round(640 * scale), (int)Math.Round(520 * scale));
        await app.WaitUntilAsync(async () => (g = await GeometryAsync(app, scale)).MenuRight <= g.PaletteLeft && g.PaletteRight <= g.ButtonsLeft + 1,
            TimeSpan.FromSeconds(10), "the minimum width");
        overflow = await app.SendAsync("menuOverflow");
        Assert.True(overflow["overflowVisible"]!.GetValue<bool>());
        Assert.Equal("Menu_File", overflow["visible"]![0]!.GetValue<string>());
    });

    /// <summary>メニューバー・入口の左右の端と、操作ボタンの左端 (クライアント領域の物理ピクセル)。</summary>
    private readonly record struct Geometry(double MenuRight, double PaletteLeft, double PaletteRight, double ButtonsLeft);

    private static async Task<Geometry> GeometryAsync(AppSession app, double scale)
    {
        JsonObject menu = await app.ElementAsync("MainMenu");
        JsonObject palette = await app.ElementAsync("TitleBar_Palette");
        JsonObject regions = await app.SendAsync("nonClientRegions");
        JsonObject state = await app.StateAsync();
        int buttonsLeft = regions["caption"]!.AsArray().Max(r => r!["right"]!.GetValue<int>()) - state["titleBarRightInset"]!.GetValue<int>();
        // 見えていない要素には位置がない (NaN にして、比べると成り立たないようにする)。
        double Edge(JsonObject e, string name) => (e[name]?.GetValue<double>() ?? double.NaN) * scale;
        return new Geometry(Edge(menu, "right"), Edge(palette, "left"), Edge(palette, "right"), buttonsLeft);
    }

    private static async Task CaptureAsync(AppSession app, string name)
    {
        if (Environment.GetEnvironmentVariable(CaptureVariable) is not { Length: > 0 } folder)
        {
            return;
        }

        await app.IdleAsync();
        await Task.Delay(800);
        Directory.CreateDirectory(folder);
        app.Screenshot().SavePng(Path.Combine(folder, name));

        // 撮ったときのタイトルバーの要素の位置 (DIP) と入力を通す領域 (物理ピクセル)。
        var layout = new JsonObject { ["nonClientRegions"] = await app.SendAsync("nonClientRegions"), ["menuOverflow"] = await app.SendAsync("menuOverflow") };
        foreach (string id in new[] { "TitleBar", "TitleBar_Icon", "MainMenu", "Menu_More", "WindowTitle", "TitleBar_Palette" })
        {
            layout[id] = await app.ElementAsync(id);
        }

        File.WriteAllText(Path.Combine(folder, Path.ChangeExtension(name, ".json")), layout.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
    }
}
