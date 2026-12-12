using System.Windows.Controls;
using System.Windows.Input;
using BedrockClient.Modules.Replay.ViewModels;

namespace BedrockClient.Modules.Replay.Views;

/// <summary>Ansicht "Replays". Logik steckt im ReplaysViewModel; hier nur reine Anzeige-Details.</summary>
public partial class ReplaysView : UserControl
{
    public ReplaysView()
    {
        InitializeComponent();
    }

    /// <summary>Protokoll immer bis zur neuesten Zeile scrollen.</summary>
    private void OnLogTextChanged(object sender, TextChangedEventArgs e) => ((TextBox)sender).ScrollToEnd();

    /// <summary>Schieberegler angefasst: Anzeige nicht mehr von der Wiedergabe verstellen lassen.</summary>
    private void OnPositionDragStarted(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is ReplaysViewModel vm)
        {
            vm.IsDraggingPosition = true;
        }
    }

    /// <summary>Schieberegler losgelassen: zu dieser Stelle springen.</summary>
    private void OnPositionDragCompleted(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is ReplaysViewModel vm)
        {
            vm.IsDraggingPosition = false;
            vm.SeekTo(PositionSlider.Value);
        }
    }
}
