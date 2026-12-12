namespace BedrockClient.Core.Modules;

/// <summary>
/// Verknüpft ein Seiten-ViewModel mit der View, die es darstellt.
/// </summary>
/// <remarks>
/// Bewusst nur mit <see cref="Type"/> beschrieben, damit Core nichts von WPF wissen muss.
/// Die App liest alle Registrierungen aus und erzeugt daraus die passenden Templates.
/// </remarks>
public sealed record PageRegistration(Type ViewModelType, Type ViewType);
