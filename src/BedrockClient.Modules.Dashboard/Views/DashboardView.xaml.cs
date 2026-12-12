using System.Windows.Controls;

namespace BedrockClient.Modules.Dashboard.Views;

/// <summary>
/// Ansicht der Startseite. Bewusst ohne Logik: Alles Verhalten steckt im DashboardViewModel.
/// Das DataContext setzt die Navigation automatisch.
/// </summary>
public partial class DashboardView : UserControl
{
    public DashboardView()
    {
        InitializeComponent();
    }
}
