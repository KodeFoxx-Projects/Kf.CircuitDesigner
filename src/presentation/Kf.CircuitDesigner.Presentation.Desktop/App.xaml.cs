namespace Kf.CircuitDesigner.Presentation.Desktop;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
    }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        return new Window(new MainPage())
        {
            Title = "Kf.CircuitDesigner",
            Width = 1440,
            Height = 900
        };
    }
}
