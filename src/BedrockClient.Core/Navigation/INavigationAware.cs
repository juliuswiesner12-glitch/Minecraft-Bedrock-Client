namespace BedrockClient.Core.Navigation;

/// <summary>
/// Optional für Seiten-ViewModels: Wird beim Betreten und Verlassen der Seite benachrichtigt,
/// z. B. um Daten zu laden oder Ressourcen freizugeben.
/// </summary>
public interface INavigationAware
{
    void OnNavigatedTo();

    void OnNavigatedFrom();
}
