using System.Windows.Data;
using System.Windows.Markup;
using BedrockClient.Core.Localization;

namespace BedrockClient.UI.Localization;

/// <summary>
/// Übersetzter Text in XAML: <c>Text="{loc:Tr Settings.Title}"</c>.
/// </summary>
/// <remarks>
/// <para>
/// Einbinden in einer View: <c>xmlns:loc="clr-namespace:BedrockClient.UI.Localization;assembly=BedrockClient.UI"</c>.
/// </para>
/// <para>
/// Intern ist das ein ganz normales Binding an <see cref="Loc.Strings"/>, also an <c>Loc.Strings[Schlüssel]</c>.
/// Wechselt die Sprache, meldet <see cref="LocalizedStrings"/> eine Änderung, und WPF aktualisiert alle Texte
/// sofort – ohne Neustart und ohne Code in den Views.
/// </para>
/// </remarks>
[MarkupExtensionReturnType(typeof(object))]
public sealed class TrExtension : MarkupExtension
{
    public TrExtension()
    {
    }

    public TrExtension(string key)
    {
        Key = key;
    }

    /// <summary>Schlüssel aus den Sprachdateien, z. B. "Settings.Title".</summary>
    [ConstructorArgument("key")]
    public string Key { get; set; } = string.Empty;

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var binding = new Binding($"[{Key}]")
        {
            Source = Loc.Strings,
            Mode = BindingMode.OneWay,
        };
        return binding.ProvideValue(serviceProvider);
    }
}
