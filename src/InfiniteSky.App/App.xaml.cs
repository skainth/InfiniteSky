namespace InfiniteSky.App;

public partial class App : Application
{
    private readonly AppShell _shell;

    public App(AppShell shell)
    {
        InitializeComponent();
        _shell = shell;
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        return new Window(_shell)
        {
            Title = "InfiniteSky Music Organizer"
        };
    }
}
