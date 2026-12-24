namespace InfiniteSky.App;

public partial class App : Application
{
    private readonly AppShell _shell;

    public App(AppShell shell)
    {
        InitializeComponent();
        _shell = shell;
#if WINDOWS
        // Light-first Workbench default; user can toggle Light/Dark live in the top bar.
        UserAppTheme = AppTheme.Light;
#endif
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(_shell)
        {
            Title = "InfiniteSky — Music Organizer"
        };
#if WINDOWS
        window.Width = 1320;
        window.Height = 820;
        window.MinimumWidth = 900;
        window.MinimumHeight = 620;
#endif
        return window;
    }
}
