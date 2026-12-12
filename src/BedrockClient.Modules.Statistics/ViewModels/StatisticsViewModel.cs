using BedrockClient.Core.Accounts;
using CommunityToolkit.Mvvm.ComponentModel;

namespace BedrockClient.Modules.Statistics.ViewModels;

/// <summary>ViewModel der (noch leeren) Premium-Statistikseite.</summary>
public sealed partial class StatisticsViewModel : ObservableObject
{
    public StatisticsViewModel(IAuthService auth)
    {
        Username = auth.CurrentSession?.Account.Username ?? string.Empty;
    }

    public string Username { get; }
}
