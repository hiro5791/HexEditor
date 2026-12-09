using System.Text.Json.Nodes;
using HexEditor.ManualTests;
using HexEditor.UITests.Infrastructure;

namespace HexEditor.UITests;

/// <summary>
/// 半自動のテストケースのうち、ハイコントラスト・グレースケールの見た目を人が判定するものの画面を撮る (判定はしない)。
/// 環境変数 HEXEDITOR_MANUAL_CAPTURE に出力先のフォルダを指定したときだけ実行する。Windows のコントラストテーマを実際に切り替える
/// (SystemContrastTheme。Dispose で元に戻す) ため、作業中の PC では明示して実行する。準備は手動テスト支援ツールと同じ CaseSetup で行う。
/// 出力: &lt;TC-ID&gt;-&lt;テーマ&gt;-&lt;n&gt;.png と、各画像がどの手順のどの状態かを書いた &lt;TC-ID&gt;.txt。
/// テーマの名前: nightsky (夜空、hc2)、aquatic (水生、hcblack)、desert (砂漠、hcwhite)、dusk (夕暮れ、hc1)、light / standard (ハイコントラストなし)。
/// グレースケール (カラー フィルター) は OS の設定を変えずに、ハイコントラストなしの画像を後から白黒にして見る。
/// </summary>
[Trait(UiTest.Category, "ManualCapture")]
public sealed class ManualCaptureTests
{
    public const string Variable = "HEXEDITOR_MANUAL_CAPTURE";

    private const string NightSky = "hc2";
    private const string Aquatic = "hcblack";
    private const string Desert = "hcwhite";
    private const string Dusk = "hc1";

    private static string Folder => Environment.GetEnvironmentVariable(Variable)!;

    private static readonly TimeSpan Wait = UiTest.Scaled(TimeSpan.FromSeconds(90));

    /// <summary>HEXEDITOR_MANUAL_CAPTURE があるときだけ実行する。</summary>
    public sealed class CaptureFactAttribute : FactAttribute
    {
        public CaptureFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(Variable)))
            {
                Skip = $"手動テストの画面の撮影は、{Variable} に出力先のフォルダを指定したときだけ実行する (Windows のコントラストテーマを切り替えるため)。";
            }
        }
    }

    /// <summary>1 つのテストケースの画像と説明。</summary>
    private sealed class Shots(string id)
    {
        private readonly List<string> _lines = [];
        private readonly Dictionary<string, int> _counts = [];

        public void Note(string text) => _lines.Add(text);

        public async Task TakeAsync(AppSession app, string theme, string what, int settleMs = 800)
        {
            await app.IdleAsync();
            await Task.Delay(settleMs);
            int n = _counts[theme] = _counts.GetValueOrDefault(theme) + 1;
            string name = $"{id}-{theme}-{n}.png";
            WindowImage image = app.Screenshot();
            image.SavePng(Path.Combine(Folder, name));
            _lines.Add($"{name} ({image.Width}x{image.Height}): {what}");
        }

        public void Write(Exception? error)
        {
            Directory.CreateDirectory(Folder);
            var all = new List<string>(_lines);
            if (error is not null)
            {
                all.Add("ERROR (撮影の途中で失敗した): " + error.Message);
            }

            File.WriteAllLines(Path.Combine(Folder, id + ".txt"), all);
        }
    }

    private static string ThemeName(string file) => file switch
    {
        NightSky => "nightsky",
        Aquatic => "aquatic",
        Desert => "desert",
        Dusk => "dusk",
        _ => file,
    };

    /// <summary>撮影の本体。失敗しても説明のファイルは残す。</summary>
    private static Task CaptureAsync(string id, Func<UiTestContext, Shots, Task> body, TimeSpan? limit = null) => UiTestContext.RunAsync(async ctx =>
    {
        var shots = new Shots(id);
        Exception? error = null;
        try
        {
            await body(ctx, shots);
        }
        catch (Exception ex)
        {
            error = ex;
            throw;
        }
        finally
        {
            shots.Write(error);
        }
    }, limit, id);

    /// <summary>手動テスト支援ツールの準備ボタンと同じ準備 (CaseSetup) をして起動する。表示言語は日本語。</summary>
    private static async Task<(AppSession App, SetupResult Setup)> StartPreparedAsync(UiTestContext ctx, string id, bool useArguments = true, IReadOnlyList<string>? files = null)
    {
        string cases = Path.Combine(AppLocator.RepositoryRoot, "docs", "test", "cases");
        TestCase testCase = TestCaseParser.ParseDirectory(cases).Single(c => c.Id == id);
        PrepBook book = PrepBook.LoadNextTo(cases);
        SetupResult setup = CaseSetup.Run(testCase, book.For(id), Path.Combine(ctx.Root, "data"), Path.Combine(ctx.Root, "prep-" + id));
        var args = new List<string>();
        for (int i = 0; i < setup.Arguments.Count; i++)
        {
            string a = setup.Arguments[i];
            if (a == "--new-instance")
            {
                continue;
            }

            if (a is "--test-profile" or "--test-hooks")
            {
                i++;
                continue;
            }

            args.Add(a);
        }

        if (!useArguments)
        {
            args.Clear();
        }

        args.AddRange(files ?? []);
        JsonObject? hooks = setup.HooksPath is { } h ? JsonNode.Parse(File.ReadAllText(h)) as JsonObject : null;
        AppSession app = await ctx.StartAsync(new AppOptions
        {
            Profile = setup.Profile,
            ExtraArgs = args,
            UiLanguage = "ja",
            Hooks = hooks,
            WaitForEditor = args.Count > 0,
        });
        await SizeAsync(app);
        return (app, setup);
    }

    /// <summary>ウィンドウの大きさを決める (前面には出さない)。full なら作業領域いっぱい (最大化の代わり。最大化はアクティブになるため)。</summary>
    private static async Task SizeAsync(AppSession app, bool full = false)
    {
        JsonObject s = await app.SendAsync("shellState");
        int wx = s["workX"]!.GetValue<int>(), wy = s["workY"]!.GetValue<int>();
        int ww = s["workWidth"]?.GetValue<int>() ?? s["monitorWidth"]!.GetValue<int>();
        int wh = s["workHeight"]?.GetValue<int>() ?? s["monitorHeight"]!.GetValue<int>();
        JsonObject request = full
            ? new JsonObject { ["x"] = wx, ["y"] = wy, ["width"] = ww, ["height"] = wh }
            : new JsonObject { ["x"] = wx + 20, ["y"] = wy + 20, ["width"] = Math.Min(1600, ww - 40), ["height"] = Math.Min(1100, wh - 40) };
        await app.SendAsync("resizePhysical", new JsonObject { ["width"] = request["width"]!.GetValue<int>(), ["height"] = request["height"]!.GetValue<int>() });
        await app.IdleAsync();
    }

    /// <summary>下のパネルの上の境界線を上へ動かす (ウィンドウの高さの半分より上まで)。</summary>
    private static async Task RaiseBottomPanelAsync(AppSession app)
    {
        await app.SendAsync("splitterKey", new JsonObject { ["id"] = "BottomSplitter", ["key"] = "Up", ["count"] = 80 });
        await app.IdleAsync();
    }

    // ---- 夜空だけで見るもの ----

    [CaptureFact]
    public Task TC_VIEW_41_02() => CaptureAsync("TC-VIEW-41-02", async (ctx, shots) =>
    {
        (AppSession app, _) = await StartPreparedAsync(ctx, "TC-VIEW-41-02");
        using SystemContrastTheme contrast = await SystemContrastTheme.ApplyAsync(NightSky);
        await shots.TakeAsync(app, "nightsky", "手順 1: 準備の状態 (TD-SEQ-1M、TD-INSP-BM-SET のブックマーク 5 件、カーソル 0x40)。背景が黒いか");
        await app.TypeAsync("AA");
        await shots.TakeAsync(app, "nightsky", "手順 2: 0x40 に AA を入力した直後 (0x40 が AA で下線付きか)");
        await app.KeyAsync("Down", count: 2);
        await app.KeyAsync("Right", shift: true, count: 5);
        JsonObject doc = await app.DocumentAsync();
        await shots.TakeAsync(app, "nightsky", $"手順 3〜5: ↓×2、Shift+→×5 の後 (選択 0x61〜0x65、カーソル 0x66)。文書の状態: cursor=0x{doc["cursor"]!.GetValue<long>():X}。AA (変更)、61〜65 (選択)、66 (カーソル)、00000100 の行 (ブックマーク table) の 4 か所を見比べる");
        await shots.TakeAsync(app, "nightsky", "手順 5 と同じ状態をもう一度 (カーソルの点滅の別の瞬間)", settleMs: 300);
    });

    [CaptureFact]
    public Task TC_INSP_24_05() => CaptureAsync("TC-INSP-24-05", async (ctx, shots) =>
    {
        (AppSession app, SetupResult setup) = await StartPreparedAsync(ctx, "TC-INSP-24-05");
        using SystemContrastTheme contrast = await SystemContrastTheme.ApplyAsync(NightSky);
        for (int i = 0; i < 8; i++)
        {
            await app.KeyAsync("F2", ctrl: true);
            await app.KeyAsync("Down");
        }

        await shots.TakeAsync(app, "nightsky", "手順 1: Ctrl+F2 と ↓ を 8 回 (00000000〜00000070 の左端のセルにブックマーク、すべて色 1)");
        if (!await app.IsShownAsync("BookmarksPanel"))
        {
            await app.CommandAsync("Command_ToggleBookmarks");
        }

        await app.WaitForAsync("BookmarksPanel");
        await shots.TakeAsync(app, "nightsky", "手順 2: ブックマークのパネルを開いた状態");

        // 手順 3〜9 の「色 > 色 N」は、ブックマークの編集の色の選択で行う (自動テスト TC-INSP-24-04 と同じ操作。結果は同じ色の設定)。
        for (int i = 1; i < 8; i++)
        {
            await app.SendAsync("bookmarkEdit", new JsonObject { ["start"] = i * 0x10 });
            (await app.WaitForAsync("Bookmark_Color" + (i + 1))).Patterns.SelectionItem.Pattern.Select();
            await app.IdleAsync();
            await app.KeyAsync("Escape");
            await app.IdleAsync();
        }

        // 編集のフライアウトが開いたままだと Hex ビューが隠れるので、閉じる。フォーカスを Hex ビューへ移しても閉じなければ、
        // 同じ設定フォルダで起動し直す (ブックマークと色は文書の付随データとして残る)。
        await app.FocusAsync("editor");
        if ((await app.SendAsync("bookmarkEditor"))["open"]!.GetValue<bool>())
        {
            await app.CommandAsync("Command_Exit");
            await app.WaitForExitAsync(UiTest.Scaled(TimeSpan.FromSeconds(30)));
            app = await ctx.StartAsync(new AppOptions { Profile = setup.Profile, ExtraArgs = [setup.Files["TD-SEQ-1M"]], UiLanguage = "ja" });
            await SizeAsync(app);
            if (!await app.IsShownAsync("BookmarksPanel"))
            {
                await app.CommandAsync("Command_ToggleBookmarks");
            }

            await app.WaitForAsync("BookmarksPanel");
            await app.GoToAsync(0x80);
            shots.Note("注: 色の編集のフライアウトを閉じるため、色を付けた後に同じ設定フォルダで HexEditor を起動し直した (カーソルを 0x80 に戻した)。");
        }

        int colored = (await app.SendAsync("bookmarks"))["bookmarks"]?.AsArray().Count ?? -1;
        shots.Note($"ブックマークの件数 (起動し直した後の確認): {colored}");

        shots.Note("注: 手順 3〜9 の右クリックメニュー「色 > 色 N」の代わりに、ブックマークの編集の色の選択 (Bookmark_ColorN) で色 2〜8 を付けた (結果の色の設定は同じ)。");
        await shots.TakeAsync(app, "nightsky", "手順 10: 8 つのブックマーク (0x00 色 1、0x10 色 2 … 0x70 色 8) を見比べる状態");
    });

    [CaptureFact]
    public Task TC_INSP_34_06() => CaptureAsync("TC-INSP-34-06", async (ctx, shots) =>
    {
        (AppSession app, _) = await StartPreparedAsync(ctx, "TC-INSP-34-06");
        using SystemContrastTheme contrast = await SystemContrastTheme.ApplyAsync(NightSky);
        await app.CommandAsync("Command_ToggleLegend");
        await app.WaitForAsync("LegendPanel");
        await app.WaitUntilAsync(async () => (await app.SendAsync("legend"))["items"]!.AsArray().Count >= 2, Wait, "the legend");
        await shots.TakeAsync(app, "nightsky", "手順 1〜3: 色付けルール A (00-0F) と B (10-1F)、凡例パネルを開いた状態。00000000 の行と 00000010 の行の枠線、凡例の A・B の見本を見比べる");
    });

    [CaptureFact]
    public Task TC_ANA_04_01() => CaptureAsync("TC-ANA-04-01", async (ctx, shots) =>
    {
        string a = ctx.TestData("TD-ANA-DIFF3-A");
        string b = ctx.TestData("TD-ANA-DIFF3-B");
        (AppSession app, _) = await StartPreparedAsync(ctx, "TC-ANA-04-01", useArguments: false, files: [a, b]);
        using SystemContrastTheme contrast = await SystemContrastTheme.ApplyAsync(NightSky);

        // 準備の --compare と手順 1 (挿入・削除を考慮した比較) を、テスト用の命令 compareOpen でまとめて行う (自動テスト TC-ANA-04-02 と同じ)。
        await app.SendAsync("compareOpen", new JsonObject { ["left"] = a, ["right"] = b, ["method"] = "insertDelete" }, UiTest.Scaled(TimeSpan.FromSeconds(60)));
        JsonObject state = await app.SendAsync("compareWait", null, Wait);
        shots.Note("注: 準備の --compare と手順 1 の方式の切り替えは、テスト用の命令 compareOpen (method=insertDelete) で行った。比較の要約: " + state["summary"]?.ToJsonString());
        await shots.TakeAsync(app, "nightsky", "手順 1: 挿入・削除を考慮した比較の結果 (ステータスバーの差分の件数)");
        await app.SendAsync("compareFocus", new JsonObject { ["right"] = true });
        await app.GoToAsync(0x100);
        await shots.TakeAsync(app, "nightsky", "手順 2〜3: 0x100 へ移動 (右側の 00000100 の行の FF FF FF FF の点線の枠 = 変更)");
        await app.GoToAsync(0x800);
        await shots.TakeAsync(app, "nightsky", "手順 4〜5: 0x800 へ移動 (右側の 00000800 の EE ×16 と縦線 = 挿入、左側の斜線の帯 = 揃えるための空白)");
        await app.GoToAsync(0xC00);
        await shots.TakeAsync(app, "nightsky", "手順 6〜7: 0xC00 へ移動 (左側の 00000C00・00000C10 の取り消し線 = 削除)");
    });

    [CaptureFact]
    public Task TC_TPL_13_01() => CaptureAsync("TC-TPL-13-01", async (ctx, shots) =>
    {
        (AppSession app, _) = await StartPreparedAsync(ctx, "TC-TPL-13-01");
        await TemplateUiTests.WaitTemplatesAsync(app);
        using SystemContrastTheme contrast = await SystemContrastTheme.ApplyAsync(NightSky);
        await TemplateEditingUiTests.TemplateHighlightsAsync(app);
        await shots.TakeAsync(app, "nightsky", "手順 1〜3: テンプレート color3 (先頭 16 バイトに color(\"accent3\")) を適用した TD-TEXT-ASCII。00000000 の行の 16 セルの塗りと線、Hex 54 68 65 20 71 とテキスト列 The quick brown が読めるか");
    });

    [CaptureFact]
    public Task TC_TPL_23_02() => CaptureAsync("TC-TPL-23-02", async (ctx, shots) =>
    {
        (AppSession app, _) = await StartPreparedAsync(ctx, "TC-TPL-23-02");
        await TemplateUiTests.WaitTemplatesAsync(app);
        using SystemContrastTheme contrast = await SystemContrastTheme.ApplyAsync(NightSky);
        await TemplateEditingUiTests.TemplateHighlightsAsync(app);
        await shots.TakeAsync(app, "nightsky", "手順 1〜3: テンプレート PNG 画像を適用した TD-PNG。00000000 の行の 16 セルに塗りがないか、8 個目と 9 個目・12 個目と 13 個目の間の線");
    });

    [CaptureFact]
    public Task TC_UI_53_01() => CaptureAsync("TC-UI-53-01", async (ctx, shots) =>
    {
        (AppSession app, _) = await StartPreparedAsync(ctx, "TC-UI-53-01");
        using SystemContrastTheme contrast = await SystemContrastTheme.ApplyAsync(NightSky);
        await app.TypeAsync("FF");
        await shots.TakeAsync(app, "nightsky", "手順 1: 0x10 に FF を入力した後 (00000010 の行の左端が FF で下線付き)");
        await app.KeyAsync("Down", count: 3);
        await shots.TakeAsync(app, "nightsky", "手順 2: ↓×3 の後 (カーソル 0x41。点滅する四角が見分けられるか)");
        await shots.TakeAsync(app, "nightsky", "手順 2 と同じ状態をもう一度 (カーソルの点滅の別の瞬間)", settleMs: 300);
        await app.KeyAsync("Up", count: 2);
        await app.KeyAsync("Right", shift: true, count: 15);
        await shots.TakeAsync(app, "nightsky", "手順 3〜5: ↑×2、Shift+→×15 の後 (選択 0x21〜0x2F)。選択範囲と 00000010 の行の FF (下線) を見る");
    });

    [CaptureFact]
    public Task TC_TOOL_25_02() => CaptureAsync("TC-TOOL-25-02", async (ctx, shots) =>
    {
        (AppSession app, _) = await StartPreparedAsync(ctx, "TC-TOOL-25-02");
        using SystemContrastTheme contrast = await SystemContrastTheme.ApplyAsync(NightSky);
        await app.CommandAsync("Command_FloatVisualizer");
        await app.SendAsync("tcFloat", ToolsCalcTests.Args("format", ("id", "float")));
        JsonObject state = await app.SendAsync("tcFloat", ToolsCalcTests.Args("decimal", ("text", "-1.5")));
        shots.Note("注: 値の入力はテスト用の命令 tcFloat で行った。状態: " + state["values"]?["Float_BitsHex"]?.ToJsonString());
        await shots.TakeAsync(app, "nightsky", "手順 1〜4: 浮動小数点のビジュアライザ (float) に -1.5 を入力した後。符号・指数部 (8 ビット)・仮数部 (23 ビット) のラベルと枠");
    });

    // ---- 複数のテーマを切り替えて見るもの ----

    [CaptureFact]
    public Task TC_AUTO_20_03() => CaptureAsync("TC-AUTO-20-03", async (ctx, shots) =>
    {
        (AppSession app, SetupResult setup) = await StartPreparedAsync(ctx, "TC-AUTO-20-03");
        await app.SendAsync("scriptUi", new JsonObject { ["action"] = "openEditor", ["path"] = setup.Files["TD-AUTO-JS-SYNTAX"] });
        await app.WaitUntilAsync(async () => (await app.SendAsync("codeEditor", new JsonObject { ["action"] = "state" }, TimeSpan.FromSeconds(120)))["open"]!.GetValue<bool>(), Wait, "the script editor");
        JsonObject editor = await app.SendAsync("codeEditor", new JsonObject { ["action"] = "wait" }, TimeSpan.FromSeconds(120));
        shots.Note("注: 準備の「新しいスクリプトに syntax.js の中身を貼り付ける」の代わりに、syntax.js をスクリプトエディタで開いた (中身は同じ)。Monaco: " + editor["isMonaco"]?.ToJsonString());
        await shots.TakeAsync(app, "standard", "参考: ハイコントラストなし (切り替える前) のスクリプトエディタ", settleMs: 1500);
        foreach ((string file, string step) in new[] { (Aquatic, "手順 1: 水生"), (Desert, "手順 2: 砂漠"), (Dusk, "手順 3: 夕暮れ"), (NightSky, "手順 4: 夜空") })
        {
            using SystemContrastTheme contrast = await SystemContrastTheme.ApplyAsync(file);
            await shots.TakeAsync(app, ThemeName(file), step + "。スクリプトエディタの const、\"text\"、0x10、// comment の色分け", settleMs: 2500);
        }

        await shots.TakeAsync(app, "standard", "手順 5: ハイコントラストを「なし」に戻した後", settleMs: 2500);
    });

    [CaptureFact]
    public Task TC_FOR_01_02() => CaptureAsync("TC-FOR-01-02", async (ctx, shots) =>
    {
        (AppSession app, _) = await StartPreparedAsync(ctx, "TC-FOR-01-02");
        await app.CommandAsync("Command_WriteBlock");
        await app.WaitUntilAsync(async () => (await app.SendAsync("tcWriteBlock", ToolsCalcTests.Args("state")))["enabled"]!.GetValue<bool>(), Wait, "write protection mode");
        await SizeAsync(app, full: true);
        shots.Note("ウィンドウの状態 (shellState): " + (await app.SendAsync("shellState")).ToJsonString());
        shots.Note("注: 手順 2 の最大化は、ウィンドウを前面に出さないため、作業領域いっぱいの大きさにすることで代えた。");
        await shots.TakeAsync(app, "standard", "手順 1〜2: 書き込み保護モードを有効にし、ウィンドウを画面いっぱいにした状態 (ハイコントラストなし)");
        foreach ((string file, string step) in new[] { (Desert, "手順 3: 砂漠"), (NightSky, "手順 4: 夜空") })
        {
            using SystemContrastTheme contrast = await SystemContrastTheme.ApplyAsync(file);
            await shots.TakeAsync(app, ThemeName(file), step + "。ステータスバーの錠と「書き込み保護」、タイトルの「[書き込み保護]」、タブの錠", settleMs: 2000);
        }

        await shots.TakeAsync(app, "standard", "手順 5: ハイコントラストを「なし」に戻した後", settleMs: 2000);
    });

    // ---- ライト (グレースケールにする元) と夜空で見るもの ----

    [CaptureFact]
    public Task TC_ANA_16_03() => CaptureAsync("TC-ANA-16-03", async (ctx, shots) =>
    {
        (AppSession app, _) = await StartPreparedAsync(ctx, "TC-ANA-16-03");
        await app.CommandAsync("Command_Classify");
        await app.WaitUntilAsync(async () => (await app.SendAsync("stats", new JsonObject { ["action"] = "state" }, TimeSpan.FromSeconds(120)))["legend"]!.AsArray().Count > 0, Wait, "the classification");
        await RaiseBottomPanelAsync(app);
        await shots.TakeAsync(app, "light", "手順 1〜2 (と 3〜5 のグレースケールの元): ライトテーマで分類の帯 4 区間と凡例 (後で白黒にして見る)");
        using SystemContrastTheme contrast = await SystemContrastTheme.ApplyAsync(NightSky);
        await shots.TakeAsync(app, "nightsky", "手順 7〜8: 夜空で分類の帯 4 区間と凡例", settleMs: 1500);
    });

    [CaptureFact]
    public Task TC_ANA_32_11() => CaptureAsync("TC-ANA-32-11", async (ctx, shots) =>
    {
        (AppSession app, SetupResult setup) = await StartPreparedAsync(ctx, "TC-ANA-32-11");
        await app.SendAsync("compareWait", null, Wait);
        JsonObject state = await app.SendAsync("structTemplate", new JsonObject { ["path"] = setup.Files["TD-ANA-STRUCT-MIXED-HXT"] }, Wait);
        shots.Note("注: 手順 1〜2 のテンプレートの選択は、テスト用の命令 structTemplate (mixed.hxt) で行った。差分の件数: " + state["diffCount"]?.ToJsonString());
        if (!await app.IsShownAsync("StructDiffsPanel"))
        {
            await app.SendAsync("panelShow", new JsonObject { ["id"] = "structDiffs" });
        }

        await RaiseBottomPanelAsync(app);
        await shots.TakeAsync(app, "light", "手順 3〜4 (と 5〜6 のグレースケールの元): ライトテーマで構造の差分の一覧 (上端)");
        await app.SendAsync("structFocus");
        await app.SendAsync("structKey", new JsonObject { ["key"] = "End" });
        await shots.TakeAsync(app, "light", "手順 6 のグレースケールの元: 一覧を下までスクロールした状態 (End キー)");
        using SystemContrastTheme contrast = await SystemContrastTheme.ApplyAsync(NightSky);
        await shots.TakeAsync(app, "nightsky", "手順 8〜9: 夜空で一覧の下端 (End キーの後)", settleMs: 1500);
        await app.SendAsync("structKey", new JsonObject { ["key"] = "Home" });
        await shots.TakeAsync(app, "nightsky", "手順 9: 夜空で一覧の上端 (Home キーの後)");
    });

    [CaptureFact]
    public Task TC_ANA_34_09() => CaptureAsync("TC-ANA-34-09", async (ctx, shots) =>
    {
        (AppSession app, _) = await StartPreparedAsync(ctx, "TC-ANA-34-09");
        JsonObject map = await FileMapUiTests.MapAsync(app, "build", regions: false);
        await FileMapUiTests.MapAsync(app, "show", regions: false);
        shots.Note("注: 手順 1 の「解析 > ファイルマップ」は、テスト用の命令 fileMap (build・show) で行った。complete=" + map["complete"]?.ToJsonString());
        await RaiseBottomPanelAsync(app);
        await shots.TakeAsync(app, "light", "手順 1〜2 (と 3〜4 のグレースケールの元): ライトテーマでファイルマップの帯と 2 段の凡例");
        using SystemContrastTheme contrast = await SystemContrastTheme.ApplyAsync(NightSky);
        await shots.TakeAsync(app, "nightsky", "手順 6〜7: 夜空でファイルマップの帯と凡例", settleMs: 1500);
    });

    // ---- フォレンジックの強調 (FOR-16) ----

    private static async Task<AppSession> StartNtfsAsync(UiTestContext ctx, string id, Shots shots)
    {
        (AppSession app, _) = await StartPreparedAsync(ctx, id);
        JsonObject shown = await app.SendAsync("fsShow", null, Wait);
        Assert.True(shown["opened"]!.GetValue<bool>(), shown.ToJsonString());
        await app.SendAsync("fsHighlight", new JsonObject { ["on"] = true });
        await app.WaitUntilAsync(async () =>
        {
            JsonObject h = await app.SendAsync("fsHighlight");
            return h["tailsReady"]!.GetValue<bool>() && h["legend"]!.GetValue<bool>();
        }, Wait, "the forensic highlights");
        shots.Note("注: 手順 1〜2 (ブラウザを表示、表示 > フォレンジックの強調) は、テスト用の命令 fsShow・fsHighlight で行った。");
        return app;
    }

    [CaptureFact]
    public Task TC_FOR_16_02() => CaptureAsync("TC-FOR-16-02", async (ctx, shots) =>
    {
        AppSession app = await StartNtfsAsync(ctx, "TC-FOR-16-02", shots);
        await app.GoToAsync(0x287000);
        await shots.TakeAsync(app, "standard", "手順 1〜3: カーソル 0x287000。00287060 の行の 5 個目のセルから右 (R、RAM スラック) と右上の凡例");
        await app.KeyAsync("PageDown");
        await shots.TakeAsync(app, "standard", "手順 4〜5: PageDown の後。00287200 の行から下 (D、ドライブスラック) と凡例");
    }, TimeSpan.FromMinutes(15));

    [CaptureFact]
    public Task TC_FOR_16_03() => CaptureAsync("TC-FOR-16-03", async (ctx, shots) =>
    {
        AppSession app = await StartNtfsAsync(ctx, "TC-FOR-16-03", shots);
        (long At, string What)[] places =
        [
            (0x6C400, "手順 4: 0x6C400 (M、メタデータ)"),
            (0x287000, "手順 5: 0x287000 (- ファイルのデータ、00287060 から R)"),
            (0x287200, "手順 6: 0x287200 (D、ドライブスラック)"),
            (0x1000000, "手順 7: 0x1000000 (U、未割り当て)"),
        ];
        foreach ((long at, string what) in places)
        {
            await app.GoToAsync(at);
            await shots.TakeAsync(app, "standard", what + "。ハイコントラストなし (後で白黒にして見る参考)");
        }

        using SystemContrastTheme contrast = await SystemContrastTheme.ApplyAsync(NightSky);
        foreach ((long at, string what) in places)
        {
            await app.GoToAsync(at);
            await shots.TakeAsync(app, "nightsky", what + "。夜空 (手順 3〜7 はこの上にグレースケール。手順 9 は Hex の文字の読みやすさ)", settleMs: 1200);
        }
    }, TimeSpan.FromMinutes(15));
}
