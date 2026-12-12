using Microsoft.Extensions.DependencyInjection;

namespace BedrockClient.Core.Modules;

/// <summary>Hilfsmethoden, mit denen Module sich und ihre Seiten registrieren.</summary>
public static class ModuleServiceCollectionExtensions
{
    /// <summary>
    /// Registriert ein Modul: Es wird als <see cref="IModule"/> verfügbar und darf seine Services eintragen.
    /// </summary>
    public static IServiceCollection AddModule<TModule>(this IServiceCollection services)
        where TModule : class, IModule, new()
    {
        var module = new TModule();
        services.AddSingleton<IModule>(module);
        module.RegisterServices(services);
        return services;
    }

    /// <summary>
    /// Registriert eine Seite: das ViewModel (pro Navigation neu erzeugt) und die zugehörige View.
    /// </summary>
    public static IServiceCollection AddPage<TViewModel, TView>(this IServiceCollection services)
        where TViewModel : class
        where TView : class
    {
        services.AddTransient<TViewModel>();
        services.AddSingleton(new PageRegistration(typeof(TViewModel), typeof(TView)));
        return services;
    }
}
