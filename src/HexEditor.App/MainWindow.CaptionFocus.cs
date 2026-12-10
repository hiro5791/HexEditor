using HexEditor.App.Controls;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace HexEditor.App;

/// <summary>
/// タイトルバー (キャプション) を押しても、キーボードのフォーカスを元の要素に残す (UI-02)。
/// キャプションを押すと、XAML はその押下をウィンドウのいちばん外側の ScrollViewer (見えない枠) へのフォーカスの移動として扱う。
/// そのままでは矢印キーなどが Hex ビューに届かない。ほかのウィンドウからタイトルバーを押して戻ったときも同じ
/// (手動テスト TC-EDIT-02-04 で、ナレーター ホームからタイトルバーを押して戻ったときに見つかった)。
/// </summary>
public sealed partial class MainWindow
{
    private WeakReference<Control>? _lastFocused;
    private bool _captionFocusQueued;

    private void InitializeCaptionFocus()
    {
        FocusManager.LosingFocus += (_, e) =>
        {
            // 見えない枠へのポインターでの移動は取り消す (キャプションや何もない所を押したとき)。
            if (e.FocusState == FocusState.Pointer && IsRootScroller(e.NewFocusedElement)
                && e.OldFocusedElement is UIElement old && ReferenceEquals(old.XamlRoot, Root.XamlRoot))
            {
                e.TryCancel();
            }
        };
        FocusManager.GotFocus += (_, e) =>
        {
            if (e.NewFocusedElement is Control control && !IsRootScroller(control) && Root.XamlRoot is { } root
                && ReferenceEquals(control.XamlRoot, root))
            {
                _lastFocused = new WeakReference<Control>(control);
            }
        };

        // 取り消せなかったとき (フォーカスが XAML の外へ出たときなど) のために、キャプションを押した後とアクティブになった後に戻す。
        InputNonClientPointerSource.GetForWindowId(AppWindow.Id).CaptionTapped += (_, _) => QueueCaptionFocus();
        Activated += (_, e) =>
        {
            if (e.WindowActivationState != WindowActivationState.Deactivated)
            {
                QueueCaptionFocus();
            }
        };
    }

    /// <summary>ウィンドウのいちばん外側の ScrollViewer (親のない ScrollViewer)。</summary>
    private static bool IsRootScroller(object? element) => element is ScrollViewer sv && VisualTreeHelper.GetParent(sv) is null;

    private void QueueCaptionFocus()
    {
        if (_captionFocusQueued)
        {
            return;
        }

        _captionFocusQueued = true;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            _captionFocusQueued = false;
            RestoreFocusAfterCaption();
        });
    }

    /// <summary>
    /// フォーカスが XAML の中にない、または見えない枠にあるときだけ、最後にフォーカスがあった要素 (なければ表示中の Hex ビュー) に戻す。
    /// </summary>
    internal bool RestoreFocusAfterCaption()
    {
        if (_closingConfirmed || Root.XamlRoot is not { } root || FocusManager.GetFocusedElement(root) is { } focused && !IsRootScroller(focused))
        {
            return false;
        }

        if (_lastFocused?.TryGetTarget(out Control? last) == true && last.IsLoaded && last.Visibility == Visibility.Visible
            && last.Focus(FocusState.Programmatic))
        {
            return true;
        }

        return CurrentView() is HexView view && view.Focus(FocusState.Programmatic);
    }
}
