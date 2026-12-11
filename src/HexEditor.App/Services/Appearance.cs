using System.Text.Json;
using System.Text.Json.Nodes;
using HexEditor.Core.Settings;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace HexEditor.App.Services;

/// <summary>
/// 外観の設定の反映: テーマ (UI-26)、アクセントカラーと背景素材 (UI-27)。ハイコントラストのときは Windows の設定に従い、
/// アクセントカラーの指定と背景素材は使わない。
/// </summary>
public static class Appearance
{
    public const string ThemeKey = "ui.theme";
    public const string AccentKey = "ui.accentColor";
    public const string BackdropKey = "ui.backdrop";

    public const string ThemeDefault = "system";
    public const string AccentDefault = "system";
    public const string BackdropDefault = "mica";

    private static readonly AccessibilitySettings Accessibility = new();

    public static bool IsHighContrast => Accessibility.HighContrast;

    public static ElementTheme ThemeOf(SettingsStore settings) => settings.GetString(ThemeKey, ThemeDefault) switch
    {
        "light" => ElementTheme.Light,
        "dark" => ElementTheme.Dark,
        _ => ElementTheme.Default,
    };

    /// <summary>起動時にアプリ全体に付けたテーマ。Default なら付けていない (Windows のアプリモードに従う)。</summary>
    public static ElementTheme ApplicationTheme { get; private set; } = ElementTheme.Default;

    /// <summary>
    /// 設定のテーマ (ライト・ダーク) をアプリ全体 (Application.RequestedTheme) にも付ける (UI-26 の仕様 6)。コードの中で
    /// Application.Current.Resources から取るテーマの色は、ウィンドウのテーマではなくアプリ全体のテーマで決まるため、付けないと
    /// Windows のアプリモードの色になる (Windows がライトで設定がダークのとき、文字が背景に溶けて読めなかった)。
    /// アプリ全体のテーマは App のコンストラクターでしか変えられないので、そこで設定のフォルダーから設定を読んで呼ぶ。
    /// </summary>
    public static void ApplyApplicationTheme(Application app, string settingsFolder)
    {
        ElementTheme theme = ThemeInFile(Path.Combine(settingsFolder, SettingsStore.FileName));
        if (theme == ElementTheme.Default)
        {
            return;
        }

        try
        {
            app.RequestedTheme = theme == ElementTheme.Dark ? Microsoft.UI.Xaml.ApplicationTheme.Dark : Microsoft.UI.Xaml.ApplicationTheme.Light;
            ApplicationTheme = theme;
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            AppLog.Warning($"The application theme was not set: {ex.Message}");
        }
    }

    /// <summary>
    /// 設定ファイルの ui.theme だけを読む。SettingsStore.Load は壊れたファイルを退避するなどの処理をするので、ここでは使わない
    /// (その処理と知らせは OnLaunched の読み込みで行う)。読めなければ Default。
    /// </summary>
    internal static ElementTheme ThemeInFile(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return ElementTheme.Default;
            }

            JsonNode? root = JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
            return root is JsonObject o && o[ThemeKey] is JsonValue v && v.TryGetValue(out string? value) ? value switch
            {
                "light" => ElementTheme.Light,
                "dark" => ElementTheme.Dark,
                _ => ElementTheme.Default,
            } : ElementTheme.Default;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return ElementTheme.Default;
        }
    }

    /// <summary>Windows のアプリモード (ライト・ダーク)。</summary>
    private static ElementTheme SystemAppMode() =>
        UiSettings.GetColorValue(UIColorType.Background) is { R: < 128 } ? ElementTheme.Dark : ElementTheme.Light;

    /// <summary>ウィンドウにテーマと背景素材を反映する。設定が変わったとき・コントラストテーマが変わったときにも呼ぶ。</summary>
    public static void Apply(Window window, FrameworkElement root, SettingsStore settings)
    {
        ElementTheme theme = ThemeOf(settings);

        // アプリ全体にテーマを付けたあとは、Default (親に従う) がそのテーマになる。「システム」は Windows のアプリモードをはっきり指定する。
        if (theme == ElementTheme.Default && ApplicationTheme != ElementTheme.Default)
        {
            theme = SystemAppMode();
        }

        root.RequestedTheme = theme;

        // 背景素材 (Mica) はウィンドウの中身の一番外側の要素のテーマに従う。画面全体のズームの入れ物 (ZoomHost) にも同じテーマを付ける。
        if (window.Content is FrameworkElement content && content != root)
        {
            content.RequestedTheme = theme;
        }

        window.AppWindow.TitleBar.PreferredTheme = theme switch
        {
            ElementTheme.Light => TitleBarTheme.Light,
            ElementTheme.Dark => TitleBarTheme.Dark,
            _ => TitleBarTheme.UseDefaultAppMode,
        };

        ApplyBackdrop(window, root, settings);

        // 設定した背景素材をログに残す (UI-27 の確認用。変わったときだけ)。
        string applied = window.SystemBackdrop is MicaBackdrop mica ? "Mica" + (mica.Kind == MicaKind.BaseAlt ? "Alt" : string.Empty) : "None";
        if (applied != _lastBackdrop)
        {
            _lastBackdrop = applied;
            AppLog.Info($"Backdrop: {applied}");
        }
    }

    /// <summary>
    /// 背景素材 (UI-27 の仕様 2・5)。Mica が使えない環境では WinUI が不透明の色にする (仕様 4)。背景素材を使わないときは、ウィンドウの一番下を
    /// テーマの色で塗る (塗らないと黒が見える。砂漠のような明るいコントラストテーマでは文字が読めなくなる)。
    /// </summary>
    public static void ApplyBackdrop(Window window, FrameworkElement root, SettingsStore settings)
    {
        string backdrop = settings.GetString(BackdropKey, BackdropDefault);
        MicaKind? wanted = IsHighContrast || backdrop == "none" ? null : backdrop == "micaAlt" ? MicaKind.BaseAlt : MicaKind.Base;

        // 同じ種類の背景素材が付いていれば付け直さない。コントラストテーマの切り替えでは色の設定の変更の知らせが何度も続けて来て、
        // そのたびに新しい MicaBackdrop に置き換えると、前の素材の後始末と次の素材の接続が重なる。ハイコントラストの解除の直後に
        // 別のハイコントラストにすると、プロセスが 0xC000027B で落ちたことがある (手動テスト TC-FOR-01-02 の撮影)。
        MicaKind? current = window.SystemBackdrop is MicaBackdrop mica ? mica.Kind : null;
        if (window.SystemBackdrop is not null and not MicaBackdrop || current != wanted)
        {
            window.SystemBackdrop = wanted is { } kind ? new MicaBackdrop { Kind = kind } : null;
            BackdropReplacements++;
        }

        if (root is Microsoft.UI.Xaml.Controls.Panel panel)
        {
            panel.Background = window.SystemBackdrop is null ? AnnotationBrushes.Get("WindowSolidBackgroundBrush", root, IsHighContrast) : null;
        }
    }

    private static string? _lastBackdrop;

    /// <summary>ウィンドウの背景素材を置き換えた回数 (テスト用。種類が変わらない呼び出しでは増えない)。</summary>
    public static int BackdropReplacements { get; private set; }

    /// <summary>ウィンドウに設定した背景素材 ("Mica"、"MicaAlt"、"None")。</summary>
    public static string? AppliedBackdrop => _lastBackdrop;

    /// <summary>
    /// アクセントカラーの指定 (UI-27 の仕様 1)。<c>SystemAccentColor</c> と派生色をアプリ内で上書きする。リソースの参照が
    /// 作られる前 (最初のウィンドウを作る前) に呼ぶ。
    /// </summary>
    public static void ApplyAccent(SettingsStore settings)
    {
        string value = settings.GetString(AccentKey, AccentDefault);
        if (IsHighContrast || !TryParseColor(value, out Color accent))
        {
            return;
        }

        ResourceDictionary resources = Application.Current.Resources;
        resources["SystemAccentColor"] = accent;
        resources["SystemAccentColorLight1"] = Lighten(accent, 0.25);
        resources["SystemAccentColorLight2"] = Lighten(accent, 0.5);
        resources["SystemAccentColorLight3"] = Lighten(accent, 0.75);
        resources["SystemAccentColorDark1"] = Darken(accent, 0.25);
        resources["SystemAccentColorDark2"] = Darken(accent, 0.5);
        resources["SystemAccentColorDark3"] = Darken(accent, 0.75);
    }

    /// <summary><c>#RRGGBB</c> を読む。</summary>
    public static bool TryParseColor(string text, out Color color)
    {
        color = default;
        if (text.Length != 7 || text[0] != '#' || !uint.TryParse(text.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out uint rgb))
        {
            return false;
        }

        color = Color.FromArgb(0xFF, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
        return true;
    }

    private static readonly UISettings UiSettings = new();

    /// <summary>
    /// アプリモード・コントラストテーマの切り替えを知らせる (UI スレッド以外から呼ばれる)。デスクトップアプリでは
    /// AccessibilitySettings.HighContrastChanged を購読できないため、色の設定の変更で代用する。
    /// </summary>
    public static event Action? SystemColorsChanged
    {
        add => UiSettings.ColorValuesChanged += (_, _) => value?.Invoke();
        remove { }
    }

    /// <summary>白に向けて t の割合だけ明るくする (派生色の計算。UI の色の直書きではない)。</summary>
    private static Color Lighten(Color c, double t) => Color.FromArgb(
        c.A, (byte)Math.Round(c.R + ((255 - c.R) * t)), (byte)Math.Round(c.G + ((255 - c.G) * t)), (byte)Math.Round(c.B + ((255 - c.B) * t)));

    /// <summary>黒に向けて t の割合だけ暗くする。</summary>
    private static Color Darken(Color c, double t) => Color.FromArgb(
        c.A, (byte)Math.Round(c.R * (1 - t)), (byte)Math.Round(c.G * (1 - t)), (byte)Math.Round(c.B * (1 - t)));
}
