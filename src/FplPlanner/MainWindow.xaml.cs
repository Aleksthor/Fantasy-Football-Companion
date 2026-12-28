using System.Windows;

namespace FplPlanner;

public partial class MainWindow : Window
{
    // The room the pages are designed for. In a smaller or larger window, everything shrinks or grows to match.
    private const double DesignWidth = 1360;
    private const double DesignHeight = 760;

    public MainWindow()
    {
        // Builds the window described in MainWindow.xaml, including the four pages.
        InitializeComponent();

        // On a small screen, don't open larger than the space above the taskbar.
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
    }

    // Same as clicking Shortlist in the menu: the pages follow the menu buttons.
    private void MyTeamPage_ShortlistRequested(object? sender, EventArgs e) => ShortlistButton.IsChecked = true;

    // The tighter direction decides the scale, so the pages always have at least the room they are designed for.
    private void ScreenArea_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        double scale = Math.Min(e.NewSize.Width / DesignWidth, e.NewSize.Height / DesignHeight);
        PageScale.ScaleX = scale;
        PageScale.ScaleY = scale;
    }
}
