using BedrockClient.Core.Localization;
using System.Windows;
using BedrockClient.App.ViewModels;

namespace BedrockClient.App.Views;

/// <summary>
/// Hauptfenster.
/// </summary>
/// <remarks>
/// Der Code-Behind enthält nur reine Fenster-Logik (Minimieren, Maximieren, Schließen),
/// die ausschließlich die View betrifft. Alles andere liegt im <see cref="MainWindowViewModel"/>.
/// </remarks>
public partial class MainWindow : Window
{
    private readonly MainWindowViewModel _viewModel;

    public MainWindow(MainWindowViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();

        StateChanged += (_, _) => UpdateWindowStateVisuals();
        Loaded += OnLoaded;

        // Der Tooltip des Maximieren-Buttons wird im Code gesetzt, muss also beim Sprachwechsel neu gesetzt werden.
        Loc.LanguageChanged += (_, _) => UpdateWindowStateVisuals();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnLoaded;
        UpdateWindowStateVisuals();
        _viewModel.NavigateToStartPage();
    }

    private void OnMinimizeClick(object sender, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);

    private void OnMaximizeRestoreClick(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized)
        {
            SystemCommands.RestoreWindow(this);
        }
        else
        {
            SystemCommands.MaximizeWindow(this);
        }
    }

    private void OnCloseClick(object sender, RoutedEventArgs e) => SystemCommands.CloseWindow(this);

    private void UpdateWindowStateVisuals()
    {
        var maximized = WindowState == WindowState.Maximized;

        // Ein maximiertes Fenster ohne Standardrahmen ragt sonst um die Rahmenbreite über den Bildschirm hinaus.
        var frame = SystemParameters.WindowResizeBorderThickness;
        RootBorder.Margin = maximized
            ? new Thickness(frame.Left + 4, frame.Top + 4, frame.Right + 4, frame.Bottom + 4)
            : new Thickness(0);

        MaximizeButton.Content = maximized ? "" : "";
        MaximizeButton.ToolTip = Loc.Get(maximized ? "Window.Restore" : "Window.Maximize");

    }
}
