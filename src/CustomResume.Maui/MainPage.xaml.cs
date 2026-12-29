namespace CustomResume.Maui
{
    public partial class MainPage : ContentPage
    {
        public MainPage()
        {
            InitializeComponent();

            // The web view is white until its page has loaded, unless told otherwise.
            blazorWebView.BlazorWebViewInitialized += (_, e) =>
            {
                BackgroundColor.ToRgba(out var red, out var green, out var blue, out var alpha);
                e.WebView.DefaultBackgroundColor = global::Windows.UI.Color.FromArgb(alpha, red, green, blue);
            };
        }
    }
}
