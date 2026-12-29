namespace CustomResume.Maui
{
    public partial class App : Application
    {
        public App()
        {
            InitializeComponent();
            UserAppTheme = DesktopTheme.Saved;
        }

        protected override Window CreateWindow(IActivationState activationState) =>
            new(new MainPage()) { Title = "Custom Resume" };
    }
}
