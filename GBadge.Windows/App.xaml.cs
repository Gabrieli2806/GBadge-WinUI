using G2806.Common.Lifecycle;
using G2806.Common.Storage;
using G2806.Common.Theming;
using Microsoft.Windows.AppLifecycle;
using Windows.ApplicationModel.Activation;

namespace GBadge.Windows;

public partial class App : Application
{
    public static Window? MainWindow { get; private set; }

    private static AppExit? _exit;

    public App()
    {
        Loc.ApplyDevLanguage("GBADGE_LANG");
        AppInfo.Initialize("GBadge");
        // A badge unplugged mid-send must never take the window down.
        CrashHandler.Install(this, keepRunning: true);
        InitializeComponent();
    }

    protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs e)
    {
        // One window per user. A second launch, or a double-clicked .gbadge
        // file, is handed to the running instance, which opens it.
        if (!SingleInstance.TryClaim("G2806.GBadge", out var activation))
        {
            Exit();
            return;
        }

        // The settings file is read here, after the claim: a second copy must not touch it.
        var settings = SettingsService.Instance.Settings;

        var window = WindowSetup.Create(new MainWindowOptions
        {
            Title = "GBadge",
            IconPath = @"Assets\gbadge.ico",
            Width = 1180,
            Height = 860,
            // Measured at 150 %: below about 1020 DIP the Messages header wraps the title to three lines and
            // cuts the capacity text; the margin is for the longer Spanish labels.
            MinWidth = 1060,
            MinHeight = 640,
        });
        MainWindow = window;
        _exit = new AppExit(window, Shutdown);

        var frame = new Frame();
        window.Content = frame;
        ThemeService.Instance.Initialize(window,
            AppearanceValues.ParseTheme(settings.ThemeMode), AppearanceValues.ParseBackdrop(settings.BackdropType));
        StorageNotice.Attach(window);
        frame.Navigate(typeof(MainPage));
        if (frame.Content is MainPage page)
            window.SetTitleBar(page.TitleBarElement);

        BadgeConnectionService.Instance.Start();
        BadgeMcp.Apply();
        OpenFileFrom(activation);

        // An activation from a later launch is delivered on the UI thread; the window is brought forward by Ready.
        SingleInstance.Activated += OpenFileFrom;
        SingleInstance.Ready(window);
        window.Activate();
    }

    /// <summary>Hands over the .gbadge file Windows launched the app with, if there is one.</summary>
    private static void OpenFileFrom(AppActivationArguments? args)
    {
        if (args is null || args.Kind != ExtendedActivationKind.File || args.Data is not IFileActivatedEventArgs files) return;
        var path = files.Files.FirstOrDefault()?.Path;
        if (path is null) return;

        // The Messages page opens it: it asks first when the design on screen would be lost.
        ProjectService.Instance.RequestOpen(path);
        MainPage.Current?.SelectNavTag("messages");
    }

    private static void Shutdown()
    {
        BadgeMcp.Host.Stop();
        ProjectService.Instance.Flush();
        BadgeConnectionService.Instance.Shutdown();
        SettingsService.Instance.Flush();
    }
}
