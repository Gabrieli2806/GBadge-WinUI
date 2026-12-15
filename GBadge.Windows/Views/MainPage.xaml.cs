namespace GBadge.Windows.Views;

public sealed partial class MainPage : Page
{
    private readonly AdaptiveNav _pane;

    public UIElement TitleBarElement => titleBar;

    public static MainPage? Current { get; private set; }

    public MainPage()
    {
        InitializeComponent();
        _pane = AdaptiveNav.Attach(NavView, titleBar, new AdaptiveNavOptions { StartCollapsed = true });
        Current = this;
        Loaded += (_, _) =>
        {
            if (NavView.SelectedItem is null) SelectNavTag("messages");
        };
    }

    public void SelectNavTag(string tag)
    {
        foreach (var item in NavView.MenuItems.OfType<NavigationViewItem>())
        {
            if ((string?)item.Tag == tag)
            {
                NavView.SelectedItem = item;
                return;
            }
        }
    }

    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        var page = args.IsSettingsSelected
            ? typeof(SettingsPage)
            : (args.SelectedItem as NavigationViewItem)?.Tag switch
            {
                "device" => typeof(DevicePage),
                _ => typeof(MessagesPage),
            };
        if (ContentFrame.CurrentSourcePageType != page) ContentFrame.Navigate(page);
    }
}
