using System.Runtime.InteropServices;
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

    // ---- Word・Excel で見るもの (出力のファイルを作る。Office での確認は別のスクリプトで行う) ----

    /// <summary>テスト用の保存先の選択の結果を差し替える。</summary>
    private static Task SavePickerAsync(AppSession app, string path) =>
        app.SendAsync("setHooks", new JsonObject { ["settings"] = new JsonObject { ["savePicker"] = path } });

    private static async Task WaitFileAsync(AppSession app, string path, string what)
    {
        await app.WaitUntilAsync(() => Task.FromResult(File.Exists(path) && new FileInfo(path).Length > 0), Wait, what);
        await app.WaitUntilAsync(async () => (await app.StateAsync())["activeOperations"]?.GetValue<int>() is null or 0, Wait, "the operations");
        await app.IdleAsync();
    }

    private static string Notices(JsonObject state) =>
        string.Join(" | ", state["notifications"]!.AsArray().Select(n => n!["message"]?.GetValue<string>() ?? string.Empty));

    [CaptureFact]
    public Task TC_EDIT_25_06() => CaptureAsync("TC-EDIT-25-06", async (ctx, shots) =>
    {
        (AppSession app, _) = await StartPreparedAsync(ctx, "TC-EDIT-25-06");

        // 準備: 0x05 に FF を入力する (変更されたバイト)。
        await app.GoToAsync(5);
        await app.TypeAsync("FF");
        await app.IdleAsync();
        JsonObject doc = await app.DocumentAsync();
        shots.Note($"準備: 0x05 に FF を入力した。bytes[0..0x20]={Convert.ToHexString(await app.BytesAsync(0, 0x20))} undoCount={doc["undoCount"]}");

        // 手順 1: Ctrl+E で 0、0x20 を選ぶ。
        await EditCommandTests.SelectRangeAsync(app, "0", "0x20");
        doc = await app.DocumentAsync();
        shots.Note($"手順 1: 選択 start={doc["selectionStart"]} length={doc["selectionLength"]}");

        // 手順 2〜4: Ctrl+Shift+C、HTML、色付けを含める、コピー。
        shots.Note("手順 2: Ctrl+Shift+C → " + (await app.KeyAsync("C", ctrl: true, shift: true))["handledBy"]);
        await app.WaitForAsync("CopyAsDialog");
        await app.IdleAsync();
        JsonArray items = (await app.SendAsync("listItems", new JsonObject { ["id"] = "CopyAs_Formats" }))["items"]!.AsArray();
        int html = items.Select(i => i!["text"]!.GetValue<string>()).ToList().FindIndex(t => t.EndsWith("HTML", StringComparison.Ordinal));
        Assert.True(html >= 0, items.ToJsonString());
        await app.SendAsync("setSelectedIndex", new JsonObject { ["id"] = "CopyAs_Formats", ["index"] = html });
        await app.IdleAsync();
        await app.WaitForAsync("CopyAs_Colors");
        await app.SendAsync("setChecked", new JsonObject { ["id"] = "CopyAs_Colors", ["value"] = true });
        await app.IdleAsync();
        shots.Note($"手順 3: 形式 [{html}] {items[html]!["text"]} を選び、CopyAs_Colors をオンにした。");
        await shots.TakeAsync(app, "standard", "手順 3: コピーの形式のダイアログ (HTML、色付けを含める)");
        string previewText = (await app.WaitForAsync("CopyAs_Preview")).Patterns.Value.Pattern.Value.Value ?? string.Empty;

        // TextBox は改行を \r にするので、コピーの出力 (CopyFormatter は \r\n) に戻す。
        string fragment = previewText.Replace("\r\n", "\r", StringComparison.Ordinal).Replace("\r", "\r\n", StringComparison.Ordinal);
        shots.Note("注: プレビューの TextBox の値は改行が CR だけになっている (" + previewText.Count(c => c == (char)13) + " 個) ため、CRLF に戻して保存した (Core の TC-EDIT-25-05 は 2 行が CRLF で区切られることを確かめている)。");
        await EditCommandTests.PressAsync(app);
        JsonObject clip = await app.SendAsync("clipboard");
        shots.Note("手順 4: コピー後のアプリの中のクリップボード (テスト用のビルドはシステムのクリップボードを使わない): formats=" + clip["formats"]?.ToJsonString());
        File.WriteAllText(Path.Combine(Folder, "TC-EDIT-25-06-clipboard-text.txt"), clip["text"]?.GetValue<string>() ?? string.Empty, new System.Text.UTF8Encoding(false));
        File.WriteAllText(Path.Combine(Folder, "TC-EDIT-25-06-fragment.html"), fragment, new System.Text.UTF8Encoding(false));
        File.WriteAllText(Path.Combine(Folder, "TC-EDIT-25-06-cfhtml.txt"), HexEditor.Core.Clipboard.HtmlClipboard.Wrap(fragment), new System.Text.UTF8Encoding(false));
        shots.Note("TC-EDIT-25-06-fragment.html: ダイアログのプレビュー (CopyAs_Preview。コピーと同じ WriteCopyAs の出力、先頭 4 KiB まで) の HTML の断片。長さ " + fragment.Length + " 文字。");
        shots.Note("TC-EDIT-25-06-cfhtml.txt: 上の断片を、アプリが「HTML Format」に入れるのと同じ HtmlClipboard.Wrap で包んだもの (Word に貼るためにシステムのクリップボードに入れる中身)。");
        shots.Note("TC-EDIT-25-06-clipboard-text.txt: コピーでアプリの中のクリップボードに入ったテキスト形式 (画面表示どおりのダンプ)。");
    });

    [CaptureFact]
    public Task TC_FIND_21_04() => CaptureAsync("TC-FIND-21-04", async (ctx, shots) =>
    {
        (AppSession app, _) = await StartPreparedAsync(ctx, "TC-FIND-21-04");
        string csv = Path.Combine(Folder, "r.csv");
        File.Delete(csv);
        await SearchResultsTests.OpenFindAsync(app, 1, string.Empty, incremental: false);
        JsonObject enc = await app.SendAsync("listItems", new JsonObject { ["id"] = "Find_Encoding" });
        int utf8 = enc["items"]!.AsArray().Select(i => i!["text"]?.GetValue<string>() ?? string.Empty).ToList().FindIndex(t => t.StartsWith("UTF-8", StringComparison.Ordinal));
        Assert.True(utf8 >= 0, enc.ToJsonString());
        await app.SendAsync("setSelectedIndex", new JsonObject { ["id"] = "Find_Encoding", ["index"] = utf8 });
        await app.UiaSetValueAsync("Find_Query", "日本");
        await app.IdleAsync();
        JsonObject kind = await app.SendAsync("listItems", new JsonObject { ["id"] = "Find_Kind" });
        enc = await app.SendAsync("listItems", new JsonObject { ["id"] = "Find_Encoding" });
        shots.Note($"手順 1〜2: 種類 [{kind["selectedIndex"]}] {kind["items"]![kind["selectedIndex"]!.GetValue<int>()]!["text"]}、文字コード [{enc["selectedIndex"]}] {enc["items"]![enc["selectedIndex"]!.GetValue<int>()]!["text"]}、検索欄「日本」");
        await SearchResultsTests.FindAllAsync(app);
        JsonObject results = await SearchResultsTests.WaitForResultsAsync(app, r => r["state"]?.GetValue<string>() == "Completed" && !r["running"]!.GetValue<bool>(), "the results");
        shots.Note($"手順 3: Alt+Enter の結果 {results["count"]} 件。行: " + (await SearchResultsTests.ResultsAsync(app, 0, 50))["rows"]?.ToJsonString());
        await SavePickerAsync(app, csv);
        Assert.True((await app.SendAsync("execute", new JsonObject { ["id"] = "search.results.export" }))["executed"]!.GetValue<bool>());
        await WaitFileAsync(app, csv, "r.csv");
        shots.Note("手順 4: 結果一覧のエクスポート (コマンド search.results.export、保存先は r.csv) → " + csv + "。通知: " + Notices(await app.StateAsync()));
        await shots.TakeAsync(app, "standard", "手順 4 の後の画面 (結果一覧)");
    });

    [CaptureFact]
    public Task TC_INSP_30_03() => CaptureAsync("TC-INSP-30-03", async (ctx, shots) =>
    {
        (AppSession app, _) = await StartPreparedAsync(ctx, "TC-INSP-30-03");
        if (!await app.IsShownAsync("BookmarksPanel"))
        {
            await app.CommandAsync("Command_ToggleBookmarks");
        }

        await app.WaitForAsync("BookmarksPanel");
        await app.IdleAsync();
        JsonObject before = await app.SendAsync("bookmarks");
        File.WriteAllText(Path.Combine(Folder, "TC-INSP-30-03-bookmarks-before.json"), before.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), new System.Text.UTF8Encoding(false));
        shots.Note($"手順 1 の前: ブックマーク {before["count"]} 件 → TC-INSP-30-03-bookmarks-before.json");
        await shots.TakeAsync(app, "standard", "手順 1 の前: ブックマーク一覧");

        string csv = Path.Combine(Folder, "bm.csv");
        string done = csv + ".excel-done";
        File.Delete(csv);
        File.Delete(done);
        await SavePickerAsync(app, csv);
        Assert.True((await app.SendAsync("execute", new JsonObject { ["id"] = "file.exportBookmarks" }))["executed"]!.GetValue<bool>());
        await WaitFileAsync(app, csv, "bm.csv");
        File.Copy(csv, Path.Combine(Folder, "bm-exported.csv"), overwrite: true);
        shots.Note("手順 1: エクスポート (コマンド file.exportBookmarks) → bm.csv (書き出した直後の写しは bm-exported.csv)。通知: " + Notices(await app.StateAsync()));

        // 手順 2〜4 は Excel の操作 (別のスクリプト)。終わると bm.csv.excel-done ができる。
        shots.Note("手順 2〜4: Excel のスクリプトの終了 (bm.csv.excel-done) を待つ。");
        await app.WaitUntilAsync(() => Task.FromResult(File.Exists(done)), TimeSpan.FromMinutes(20), "the Excel step (bm.csv.excel-done)");
        shots.Note("手順 2〜4: Excel のスクリプトが終わった: " + File.ReadAllText(done).Trim());

        // 手順 5: インポート → 置き換える。
        await app.SendAsync("setHooks", new JsonObject { ["settings"] = new JsonObject { ["openPicker"] = new JsonArray(csv) } });
        await app.SendAsync("startCommand", new JsonObject { ["id"] = "file.importBookmarks" });
        (await app.WaitForAsync("Bookmarks_ImportReplace")).Patterns.SelectionItem.Pattern.Select();
        await app.IdleAsync();
        await app.UiaInvokeAsync("Bookmarks_ImportOk");
        await app.IdleAsync();
        await Task.Delay(1000);
        await app.IdleAsync();

        // 手順 6: 一覧を見る。
        JsonObject state = await app.StateAsync();
        JsonObject after = await app.SendAsync("bookmarks");
        File.WriteAllText(Path.Combine(Folder, "TC-INSP-30-03-bookmarks-after.json"), after.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), new System.Text.UTF8Encoding(false));
        shots.Note($"手順 5〜6: インポート (置き換える) の後: ブックマーク {after["count"]} 件 → TC-INSP-30-03-bookmarks-after.json");
        shots.Note("InfoBar (通知): " + Notices(state));
        await shots.TakeAsync(app, "standard", "手順 6: インポートの後のブックマーク一覧と InfoBar");
    });

    [CaptureFact]
    public Task TC_TPL_25_03() => CaptureAsync("TC-TPL-25-03", async (ctx, shots) =>
    {
        (AppSession app, _) = await StartPreparedAsync(ctx, "TC-TPL-25-03");
        await TemplateUiTests.WaitTemplatesAsync(app);
        string csv = Path.Combine(Folder, "tpl-ja.csv");
        File.Delete(csv);
        await SavePickerAsync(app, csv);
        await app.SendAsync("startCommand", new JsonObject { ["id"] = "templates.export" });
        FlaUI.Core.AutomationElements.AutomationElement format = await app.WaitForAsync("TplExport_Format");
        await app.IdleAsync();
        FlaUI.Core.AutomationElements.AutomationElement csvItem = format.FindFirstDescendant(cf => cf.ByName("CSV"))
            ?? throw new InvalidOperationException("The CSV item was not found.");
        csvItem.Patterns.SelectionItem.Pattern.Select();
        await app.IdleAsync();
        shots.Note("手順 1〜2: テンプレートの結果のエクスポート (コマンド templates.export) のダイアログで CSV を選んだ。");
        await shots.TakeAsync(app, "standard", "手順 2: エクスポートのダイアログ (CSV)");
        await app.SendAsync("dialogButton", new JsonObject { ["name"] = "PrimaryButton" });
        await WaitFileAsync(app, csv, "tpl-ja.csv");
        shots.Note("手順 3: 保存 → " + csv + "。通知: " + Notices(await app.StateAsync()));
    });

    [CaptureFact]
    public Task TC_TOOL_10_03() => CaptureAsync("TC-TOOL-10-03", async (ctx, shots) =>
    {
        (AppSession app, _) = await StartPreparedAsync(ctx, "TC-TOOL-10-03");
        string rtf = Path.Combine(Folder, "dump.rtf");
        File.Delete(rtf);
        await app.SendAsync("startCommand", new JsonObject { ["id"] = "file.export" });
        await app.WaitForDialogAsync("ExportDialog");
        JsonObject state = await app.SendAsync("transfer", new JsonObject { ["format"] = "rtf", ["target"] = 0, ["path"] = rtf });
        shots.Note("手順 1〜3: ファイル > エクスポート (file.export)、形式 rtf、保存先 dump.rtf。ダイアログの状態: format=" + state["format"] + " fields=" + state["fields"]?.ToJsonString() + " summary=" + state["summary"]);
        File.WriteAllText(Path.Combine(Folder, "TC-TOOL-10-03-preview.txt"), state["preview"]?.GetValue<string>() ?? string.Empty, new System.Text.UTF8Encoding(false));
        await shots.TakeAsync(app, "standard", "手順 2〜3: エクスポートのダイアログ (RTF)");
        await app.SendAsync("dialogButton", new JsonObject { ["name"] = "PrimaryButton" });
        await WaitFileAsync(app, rtf, "dump.rtf");
        shots.Note("手順 4: エクスポート → " + rtf + " (" + new FileInfo(rtf).Length + " bytes)。通知: " + Notices(await app.StateAsync()));
    });

    // ---- 表示倍率の異なるモニター (TC-VIEW-01-07) ----

    /// <summary>
    /// 2 台目のモニター (主でないもの) をあらかじめ 150% にしてから実行する。ウィンドウを SetWindowPos (アクティブにしない) で
    /// 2 台目へ移し、また戻す。座標はスレッドの DPI 認識を Per-Monitor V2 にして物理ピクセルで扱う。
    /// </summary>
    [CaptureFact]
    public Task TC_VIEW_01_07() => CaptureAsync("TC-VIEW-01-07", async (ctx, shots) =>
    {
        (AppSession app, _) = await StartPreparedAsync(ctx, "TC-VIEW-01-07");
        List<Dpi.Monitor> monitors = Dpi.Monitors();
        foreach (Dpi.Monitor m in monitors)
        {
            shots.Note($"モニター {m.Device}: primary={m.Primary} rect=({m.Left},{m.Top})-({m.Right},{m.Bottom}) work=({m.WorkLeft},{m.WorkTop})-({m.WorkRight},{m.WorkBottom}) GetDpiForMonitor={m.Dpi}");
        }

        Dpi.Monitor primary = monitors.Single(m => m.Primary);
        Dpi.Monitor other = monitors.First(m => !m.Primary);

        // 100% のモニターに、150% にしても 2 台目に収まる大きさで置く。
        Dpi.Move(app.Hwnd, primary.WorkLeft + 40, primary.WorkTop + 40, 1100, 720);
        await app.IdleAsync();
        await Task.Delay(1000);

        await ViewOps.GoToAsync(app, "0x12340");
        int step = 0;

        async Task RecordAsync(string what, uint expectedDpi)
        {
            await app.WaitUntilAsync(async () =>
            {
                await app.IdleAsync();
                return Dpi.WindowDpi(app.Hwnd) == expectedDpi
                    && Math.Abs((await app.RenderAsync())["rasterizationScale"]!.GetValue<double>() - (expectedDpi / 96.0)) < 0.001;
            }, Wait, "the DPI change " + expectedDpi);
            await app.IdleAsync();
            await Task.Delay(1500);
            await app.IdleAsync();
            JsonObject doc = await app.DocumentAsync();
            JsonObject render = await app.RenderAsync();
            long cursor = doc["cursor"]!.GetValue<long>();
            long topRow = doc["topRow"]!.GetValue<long>();
            int bytesPerRow = render["bytesPerRow"]!.GetValue<int>();
            string firstRowText = render["rows"]?[0]?["offsetText"]?.GetValue<string>() ?? "?";
            string statusOffset = await app.UiaNameAsync("Status_Offset");
            string statusPosition = app.TextOrEmpty("Status_Position");
            (int x, int y, int w, int h) = Dpi.Rect(app.Hwnd);
            string monitor = Dpi.MonitorOf(app.Hwnd);
            nint fg = Dpi.Foreground();
            step++;
            string name = $"TC-VIEW-01-07-{step}.png";
            WindowImage image = Dpi.Capture(app.Hwnd);
            image.SavePng(Path.Combine(Folder, name));
            shots.Note($"[{step}] {what}");
            shots.Note($"    cursor (document)=0x{cursor:X}  status Status_Offset=\"{statusOffset}\"  Status_Position=\"{statusPosition}\"");
            shots.Note($"    topRow={topRow} (x {bytesPerRow} = top offset 0x{topRow * bytesPerRow:X})  first drawn row offsetText={firstRowText}  visibleRows={render["visibleRows"]}");
            shots.Note($"    GetDpiForWindow={Dpi.WindowDpi(app.Hwnd)}  rasterizationScale={render["rasterizationScale"]}  monitor={monitor}");
            shots.Note($"    window rect (physical) x={x} y={y} w={w} h={h}  cellWidth={render["cellWidth"]} rowHeight={render["rowHeight"]} fontSize={render["fontSize"]} surface={render["surfaceWidth"]}x{render["surfaceHeight"]}");
            shots.Note($"    foreground hwnd=0x{fg:X} (app hwnd=0x{app.Hwnd:X}, app is foreground={fg == app.Hwnd})");
            shots.Note($"    {name} ({image.Width}x{image.Height})");
        }

        uint dpi0 = Dpi.WindowDpi(app.Hwnd);
        await RecordAsync("手順 2: 100% のモニターで 0x12340 へ移動した後", dpi0);

        Dpi.Move(app.Hwnd, other.WorkLeft + 60, other.WorkTop + 60, 0, 0);
        await RecordAsync($"手順 3〜4: ウィンドウ全体を {other.Device} (GetDpiForMonitor={other.Dpi}) へ移した後", other.Dpi);

        Dpi.Move(app.Hwnd, primary.WorkLeft + 40, primary.WorkTop + 40, 0, 0);
        await RecordAsync($"手順 5〜6: 元のモニター {primary.Device} へ戻した後", primary.Dpi);
    });

    /// <summary>
    /// 2 台目のモニター (主でないもの) をあらかじめ 200% にしてから実行する。TC-VIEW-01-07 と同じく、SetWindowPos (アクティブにしない) で
    /// 2 台目へ移し、また戻す。200% で 2 台目に収まるよう、100% では 800x520 (物理ピクセル) にしておく。
    /// </summary>
    [CaptureFact]
    public Task TC_UI_53_03() => CaptureAsync("TC-UI-53-03", async (ctx, shots) =>
    {
        (AppSession app, _) = await StartPreparedAsync(ctx, "TC-UI-53-03");
        List<Dpi.Monitor> monitors = Dpi.Monitors();
        foreach (Dpi.Monitor m in monitors)
        {
            shots.Note($"モニター {m.Device}: primary={m.Primary} rect=({m.Left},{m.Top})-({m.Right},{m.Bottom}) work=({m.WorkLeft},{m.WorkTop})-({m.WorkRight},{m.WorkBottom}) GetDpiForMonitor={m.Dpi}");
        }

        Dpi.Monitor primary = monitors.Single(m => m.Primary);
        Dpi.Monitor other = monitors.First(m => !m.Primary);
        Dpi.Move(app.Hwnd, primary.WorkLeft + 40, primary.WorkTop + 40, 800, 520);
        await app.IdleAsync();
        await Task.Delay(1000);
        int step = 0;

        async Task RecordAsync(string what, uint expectedDpi)
        {
            await app.WaitUntilAsync(async () =>
            {
                await app.IdleAsync();
                return Dpi.WindowDpi(app.Hwnd) == expectedDpi
                    && Math.Abs((await app.RenderAsync())["rasterizationScale"]!.GetValue<double>() - (expectedDpi / 96.0)) < 0.001;
            }, Wait, "the DPI change " + expectedDpi);
            await app.IdleAsync();
            await Task.Delay(1500);
            await app.IdleAsync();
            JsonObject doc = await app.DocumentAsync();
            JsonObject render = await app.RenderAsync();
            (int x, int y, int w, int h) = Dpi.Rect(app.Hwnd);
            nint fg = Dpi.Foreground();
            step++;
            string name = $"TC-UI-53-03-{step}.png";
            WindowImage image = Dpi.Capture(app.Hwnd);
            image.SavePng(Path.Combine(Folder, name));
            double scale = render["rasterizationScale"]!.GetValue<double>();
            double cell = render["cellWidth"]!.GetValue<double>();
            double row = render["rowHeight"]!.GetValue<double>();
            shots.Note($"[{step}] {what}");
            shots.Note($"    GetDpiForWindow={Dpi.WindowDpi(app.Hwnd)}  rasterizationScale={scale}  monitor={Dpi.MonitorOf(app.Hwnd)}");
            shots.Note($"    fontSize={render["fontSize"]} (DIP)  cellWidth={cell} DIP = {cell * scale:0.###} px  rowHeight={row} DIP = {row * scale:0.###} px  proportional={render["proportional"]}");
            shots.Note($"    window rect (physical) x={x} y={y} w={w} h={h}  surface={render["surfaceWidth"]}x{render["surfaceHeight"]} DIP  visibleRows={render["visibleRows"]}");
            shots.Note($"    cursor=0x{doc["cursor"]!.GetValue<long>():X}  topRow={doc["topRow"]}  first drawn row offsetText={render["rows"]?[0]?["offsetText"]?.GetValue<string>()}");
            shots.Note($"    foreground hwnd=0x{fg:X} (app hwnd=0x{app.Hwnd:X}, app is foreground={fg == app.Hwnd})");
            shots.Note($"    {name} ({image.Width}x{image.Height})");
        }

        await RecordAsync("前提: 100% のモニターで TD-SEQ-1M を開いた状態", primary.Dpi);
        Dpi.Move(app.Hwnd, other.WorkLeft + 40, other.WorkTop + 20, 0, 0);
        await RecordAsync($"手順 1〜2: ウィンドウを {other.Device} (GetDpiForMonitor={other.Dpi}) へ移した後", other.Dpi);
        Dpi.Move(app.Hwnd, primary.WorkLeft + 40, primary.WorkTop + 40, 0, 0);
        await RecordAsync($"手順 3〜4: 元のモニター {primary.Device} へ戻した後", primary.Dpi);
    });

    /// <summary>TC-VIEW-01-07 用。スレッドの DPI 認識を Per-Monitor V2 にして呼ぶ。</summary>
    private static class Dpi
    {
        public sealed record Monitor(string Device, bool Primary, int Left, int Top, int Right, int Bottom, int WorkLeft, int WorkTop, int WorkRight, int WorkBottom, uint Dpi);

        private const nint PerMonitorV2 = -4;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct MonitorInfoEx
        {
            public int Size;
            public int L, T, R, B, WL, WT, WR, WB;
            public uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)]
            public string Device;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rc
        {
            public int L, T, R, B;
        }

        private delegate bool MonEnum(nint mon, nint dc, nint rect, nint data);

        [DllImport("user32.dll")]
        private static extern nint SetThreadDpiAwarenessContext(nint ctx);

        [DllImport("user32.dll")]
        private static extern bool EnumDisplayMonitors(nint dc, nint clip, MonEnum cb, nint data);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern bool GetMonitorInfoW(nint mon, ref MonitorInfoEx mi);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(nint mon, int type, out uint x, out uint y);

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(nint hwnd);

        [DllImport("user32.dll")]
        private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int cx, int cy, uint flags);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(nint hwnd, out Rc rect);

        [DllImport("user32.dll")]
        private static extern nint MonitorFromWindow(nint hwnd, uint flags);

        [DllImport("user32.dll")]
        private static extern nint GetForegroundWindow();

        private static T Aware<T>(Func<T> f)
        {
            nint old = SetThreadDpiAwarenessContext(PerMonitorV2);
            try
            {
                return f();
            }
            finally
            {
                SetThreadDpiAwarenessContext(old);
            }
        }

        private static Monitor Info(nint mon)
        {
            var mi = new MonitorInfoEx { Size = Marshal.SizeOf<MonitorInfoEx>() };
            GetMonitorInfoW(mon, ref mi);
            GetDpiForMonitor(mon, 0, out uint x, out _);
            return new Monitor(mi.Device, (mi.Flags & 1) != 0, mi.L, mi.T, mi.R, mi.B, mi.WL, mi.WT, mi.WR, mi.WB, x);
        }

        public static List<Monitor> Monitors() => Aware(() =>
        {
            var list = new List<Monitor>();
            EnumDisplayMonitors(0, 0, (mon, _, _, _) =>
            {
                list.Add(Info(mon));
                return true;
            }, 0);
            return list;
        });

        public static string MonitorOf(nint hwnd) => Aware(() => Info(MonitorFromWindow(hwnd, 2)).Device);

        public static uint WindowDpi(nint hwnd) => GetDpiForWindow(hwnd);

        public static nint Foreground() => GetForegroundWindow();

        /// <summary>SWP_NOACTIVATE | SWP_NOZORDER (cx = 0 なら SWP_NOSIZE も)。</summary>
        public static void Move(nint hwnd, int x, int y, int cx, int cy) => Aware(() =>
        {
            uint flags = 0x0010 | 0x0004 | (cx == 0 ? 0x0001u : 0u);
            if (!SetWindowPos(hwnd, 0, x, y, cx, cy, flags))
            {
                throw new InvalidOperationException("SetWindowPos failed: " + Marshal.GetLastPInvokeError());
            }

            return true;
        });

        public static (int X, int Y, int W, int H) Rect(nint hwnd) => Aware(() =>
        {
            GetWindowRect(hwnd, out Rc r);
            return (r.L, r.T, r.R - r.L, r.B - r.T);
        });

        public static WindowImage Capture(nint hwnd) => Aware(() => WindowImage.Capture(hwnd));
    }
}
