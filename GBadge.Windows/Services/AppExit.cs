using System.Runtime.InteropServices;
using G2806.Common.Lifecycle;
using G2806.Common.Tray;
using WinRT.Interop;

namespace GBadge.Windows.Services;

/// <summary>
/// Closes the app without losing changes or cutting a send in half: it asks about a design that could not be
/// autosaved, waits for the send that is running, says so on screen, and tells Windows when the session is ending. The library's <see cref="CloseToTray"/> runs the exit; GBadge has no
/// tray icon, so closing the window always exits.
/// </summary>
public sealed class AppExit
{
    /// <summary>
    /// The longest a close waits. The PL2303 protocols need under 20 seconds with a full badge; Bluetooth has no
    /// fixed pace. After this the badge is taken for stuck.
    /// </summary>
    private static readonly TimeSpan SendLimit = TimeSpan.FromSeconds(60);

    private const uint WM_QUERYENDSESSION = 0x0011;

    private readonly CloseToTray _close;
    private readonly nint _window;
    private readonly Action _shutdown;
    private bool _sessionEnding;

    /// <param name="window">The main window.</param>
    /// <param name="shutdown">Saves and stops everything; runs once, after the send.</param>
    public AppExit(Window window, Action shutdown)
    {
        _shutdown = shutdown;
        _window = WindowNative.GetWindowHandle(window);
        _close = new CloseToTray(window, () => CloseAction.Exit, ExitAsync)
        {
            HideWindowDuringExit = false,
            ExitTimeout = Timeout.InfiniteTimeSpan,      // SendLimit is the limit: at the library's, nothing would be saved
        };
        var hook = new WindowMessageHook(window);
        hook.Message += OnMessage;
        _close.Track(hook);
    }

    private async Task<bool> ExitAsync()
    {
        if (!await KeepDesignAsync()) return false;

        var sent = BadgeConnectionService.Instance.CloseAsync();
        if (!sent.IsCompleted) await WaitAsync(sent);
        try
        {
            _shutdown();
        }
        catch (Exception ex)
        {
            // An exception here would call the exit off, and the window could not be closed any more.
            AppLog.Error(ex, "AppExit");
        }
        return true;
    }

    /// <summary>False when the user wants to stay. Nothing to ask when the next start opens the design as it is.</summary>
    private async Task<bool> KeepDesignAsync()
    {
        var project = ProjectService.Instance;
        project.Flush();
        // Nobody is there to answer when the session ends; the design is in its rescue file by now.
        if (_sessionEnding || !project.AskBeforeClosing || MessagesPage.Instance is not { } page) return true;

        // The page shows why when saving fails.
        MainPage.Current?.SelectNavTag("messages");
        if (!await page.ConfirmDiscardAsync()) return false;
        if (project.AskBeforeClosing) project.Discard();
        return true;
    }

    private static async Task WaitAsync(Task sent)
    {
        using var over = new CancellationTokenSource();
        var dialog = new ContentDialog
        {
            Title = Loc.Get("ClosingSendTitle"),
            Content = new TextBlock { Text = Loc.Get("ClosingSendBody"), TextWrapping = TextWrapping.Wrap },
            PrimaryButtonText = Loc.Get("ClosingSendNow"),
        };
        // Escape would leave the window without an explanation.
        dialog.Closing += (_, e) => e.Cancel = e.Result == ContentDialogResult.None && !over.IsCancellationRequested;

        var limit = Task.Delay(SendLimit, over.Token);
        var closeNow = Dialogs.ShowQueuedAsync(dialog, over.Token);
        if (await Task.WhenAny(sent, limit, closeNow) == closeNow && await closeNow != ContentDialogResult.Primary)
            await Task.WhenAny(sent, limit);             // the dialog could not be shown

        if (!sent.IsCompleted) AppLog.Write($"Closed during a send ({(limit.IsCompleted ? "it took too long" : "the user did not wait")}).");
        over.Cancel();
    }

    /// <summary>
    /// Windows wants to end the session. The last edits are written now. During a send the answer is no, with the reason Windows shows on its own
    /// screen, and the app exits as soon as the send is over. The user can still choose to end the session there.
    /// </summary>
    private void OnMessage(uint message, nuint wParam, nint lParam, ref nint? result)
    {
        if (message != WM_QUERYENDSESSION) return;
        ProjectService.Instance.Flush();
        if (!BadgeConnectionService.Instance.IsSending) return;
        _sessionEnding = true;
        ShutdownBlockReasonCreate(_window, Loc.Get("ClosingSendTitle"));      // goes away with the window
        result = 0;
        UiThread.Post(() => _ = _close.ExitAsync());
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool ShutdownBlockReasonCreate(nint window, string reason);
}
