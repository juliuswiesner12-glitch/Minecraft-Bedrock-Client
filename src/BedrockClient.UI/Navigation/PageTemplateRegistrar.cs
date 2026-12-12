using System.Windows;
using BedrockClient.Core.Modules;

namespace BedrockClient.UI.Navigation;

/// <summary>
/// Erzeugt für jede <see cref="PageRegistration"/> ein implizites DataTemplate.
/// </summary>
/// <remarks>
/// Dadurch genügt im Hauptfenster ein <c>ContentControl</c>, dessen Content an das aktuelle
/// Seiten-ViewModel gebunden ist: WPF sucht automatisch das passende Template und erzeugt die View.
/// Module müssen dafür keinen XAML-Code im Hauptprojekt hinterlegen.
/// </remarks>
public static class PageTemplateRegistrar
{
    public static void Register(ResourceDictionary resources, IEnumerable<PageRegistration> pages)
    {
        foreach (var page in pages)
        {
            if (!typeof(FrameworkElement).IsAssignableFrom(page.ViewType))
            {
                throw new InvalidOperationException(
                    $"Die View '{page.ViewType.Name}' für '{page.ViewModelType.Name}' muss ein FrameworkElement sein.");
            }

            var template = new DataTemplate(page.ViewModelType)
            {
                VisualTree = new FrameworkElementFactory(page.ViewType),
            };
            template.Seal();

            resources[new DataTemplateKey(page.ViewModelType)] = template;
        }
    }
}
