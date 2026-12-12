using System.Windows.Controls;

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
}
