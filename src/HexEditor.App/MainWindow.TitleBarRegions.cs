using HexEditor.App.Services;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Graphics;

namespace HexEditor.App;

/// <summary>
/// タイトルバーの入力を通す領域 (UI-02 の仕様 5)。TitleBar は LeftHeader・Content の欄全体を入力を通す領域にするので、
/// アイコンとタイトルの文字列まで Passthrough になり、そこをドラッグしてもウィンドウが動かない (長いタイトルではドラッグできる
/// 余白がほとんど残らない)。入力を通す領域を、対話する要素 (メニューバーとコマンドパレットの入口) の矩形だけに置き直す。
/// </summary>
public sealed partial class MainWindow
{
    private bool _titleBarRegionsQueued;

    /// <summary>入力を通す領域を置き直すきっかけを登録する (TitleBar が自分の領域を設定し直す場面のあと)。</summary>
    private void InitializeTitleBarRegions()
    {
        // タイトルの文字の色はテーマから取る。何も指定しないと TitleBar が非アクティブのウィンドウで付ける色を受け継ぎ、その色は Windows のテーマのまま
        // なので、Windows がライトでアプリがダークだと、暗い背景に暗い文字になる (手動テスト TC-UI-02-06 で見つかった)。
        Root.ActualThemeChanged += (_, _) => UpdateTitleForeground();
        UpdateTitleForeground();

        // 要素の大きさが変わらずに位置だけ動くことがあり (タイトルが長くなると入口のボタンが右へ動く)、SizeChanged では足りない。
        AppTitleBar.LayoutUpdated += (_, _) => QueueTitleBarRegions();
        AppTitleBar.Loaded += (_, _) => QueueTitleBarRegions();
        AppTitleBar.RegisterPropertyChangedCallback(UIElement.VisibilityProperty, (_, _) => QueueTitleBarRegions());
        WindowTitle.SizeChanged += (_, _) => ResetPaletteButtonFit();
        Root.Loaded += (_, _) =>
        {
            if (Root.XamlRoot is { } xamlRoot)
            {
                xamlRoot.Changed += (_, _) => QueueTitleBarRegions();
            }
        };

        // TitleBar が領域を自分の値 (LeftHeader・Content の欄全体) に戻したら、すぐ置き直す。戻ったままだとタイトルをドラッグできず、
        // 閉じるボタンも押せない (手動テスト TC-UI-02-03 で、ディスクを開いたあとに起きた)。
        InputNonClientPointerSource.GetForWindowId(AppWindow.Id).RegionsChanged += (_, _) => QueueTitleBarRegions();
    }

    /// <summary>ウィンドウが前面にあるか (Activated で更新する)。</summary>
    private bool _titleActive = true;

    /// <summary>
    /// タイトルの色。前面にないときは薄い色にする (UI-02 の仕様 6)。色はウィンドウのテーマ (設定のライト・ダーク) で取る
    /// (Application.Current.Resources から取ると OS のテーマの色になり、OS がライトでアプリがダークのとき、ほとんど見えなくなる)。
    /// </summary>
    private void UpdateTitleForeground() => WindowTitle.Foreground = AnnotationBrushes.Get(
        _titleActive ? "TextFillColorPrimaryBrush" : "TextFillColorDisabledBrush", Root, Appearance.IsHighContrast);

    private void SetTitleActive(bool active)
    {
        _titleActive = active;
        UpdateTitleForeground();
    }

    /// <summary>タイトルの右 (入口のボタン) に残す幅 (DIP): アイコンだけの入口 (最大 48) と余白。</summary>
    private const double TitlePaletteReserve = 56;

    /// <summary>
    /// タイトルの最大幅を、タイトルバーの幅から他の欄 (余白・操作ボタンの分・メニューバー) と入口のボタンの分を引いた幅にする。
    /// メニューバーは、入りきらないメニューを「…」に移したあとの幅 (MainWindow.MenuOverflow.cs)。
    /// LeftHeader の欄は幅が Auto なので、上限がないと長いタイトルが省略されずに入口のボタンを右の外へ押し出す。
    /// </summary>
    private void UpdateTitleMaxWidth()
    {
        if (AppTitleBar.ActualWidth <= 0 || TitleBarFixedWidth() is not { } others)
        {
            return;
        }

        // タイトルの前 (左の余白・アイコン・メニューバー・間隔) の幅。ActualOffset は書字方向によらず親の中の位置。
        double before = WindowTitle.ActualOffset.X;
        double max = Math.Max(0, AppTitleBar.ActualWidth - others - before - TitlePaletteReserve);
        if (Math.Abs(WindowTitle.MaxWidth - max) >= 0.5)
        {
            WindowTitle.MaxWidth = max;
        }
    }

    /// <summary>TitleBar の更新 (同じレイアウトの処理の中で動く) が終わったあとに置き直す。</summary>
    private void QueueTitleBarRegions()
    {
        if (_titleBarRegionsQueued)
        {
            return;
        }

        _titleBarRegionsQueued = true;
        DispatcherQueue.TryEnqueue(() =>
        {
            _titleBarRegionsQueued = false;

            // 入りきらないメニューを「…」に移す (UI-03 の仕様 8)。移したら、メニューバーの幅が変わったレイアウトのあとでもう一度置き直す。
            // 入口の文字列が入るかも確かめ直す (メニューバーが狭くなると、虫眼鏡のアイコンだけにしなくてよくなることがある)。
            if (UpdateMenuOverflow())
            {
                ResetPaletteButtonFit();
                return;
            }

            UpdateTitleMaxWidth();
            UpdatePaletteButtonFit();
            ApplyTitleBarRegions();
        });
    }

    /// <summary>入力を通す領域を、見えている対話する要素の矩形 (クライアント領域の物理ピクセル) だけにする。</summary>
    private void ApplyTitleBarRegions()
    {
        // 閉じたウィンドウでは何もしない。閉じる途中の SizeChanged・XamlRoot.Changed で予約した処理が閉じたあとに動くことがあり、
        // そのときは AppWindow が null になる。DispatcherQueue の処理の中の例外は Application.UnhandledException に来ず、
        // プロセスが 0xC000027B で落ちる (2 つ目のウィンドウを閉じると落ちていた)。
        if (_closingConfirmed || AppWindow is not { } appWindow || Root.XamlRoot is not { } xamlRoot)
        {
            return;
        }

        var source = InputNonClientPointerSource.GetForWindowId(appWindow.Id);
        var rects = new List<RectInt32>();
        if (AppTitleBar.Visibility == Visibility.Visible)
        {
            double scale = xamlRoot.RasterizationScale;

            // 操作ボタンの上は入力を通さない (通すと閉じるボタンが押せなくなる)。
            int leftLimit = appWindow.TitleBar.LeftInset;
            int rightLimit = appWindow.ClientSize.Width - appWindow.TitleBar.RightInset;
            foreach (FrameworkElement? element in new FrameworkElement?[] { MainMenu, _paletteButton })
            {
                if (element is not { Visibility: Visibility.Visible, ActualWidth: > 0, ActualHeight: > 0 })
                {
                    continue;
                }

                // 右から左に書く言語でも、ウィンドウ (null) への変換で左右反転を含んだ実際の位置になる。
                var bounds = element.TransformToVisual(null).TransformBounds(new Windows.Foundation.Rect(0, 0, element.ActualWidth, element.ActualHeight));
                int left = Math.Max((int)Math.Floor(bounds.Left * scale), leftLimit);
                int top = (int)Math.Floor(bounds.Top * scale);
                int right = Math.Min((int)Math.Ceiling(bounds.Right * scale), rightLimit);
                int bottom = (int)Math.Ceiling(bounds.Bottom * scale);
                if (right > left && bottom > top && right > 0 && bottom > 0)
                {
                    rects.Add(new RectInt32(left, top, right - left, bottom - top));
                }
            }
        }

        // 領域が 1 つもないときは空の配列ではなく null が返る (全画面のまま起動すると、ここで落ちていた)。
        if ((source.GetRegionRects(NonClientRegionKind.Passthrough) ?? []).SequenceEqual(rects))
        {
            return;
        }

        source.SetRegionRects(NonClientRegionKind.Passthrough, [.. rects]);
    }
}
