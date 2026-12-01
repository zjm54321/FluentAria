using Microsoft.Extensions.DependencyInjection;

namespace FluentAria.App.Contracts;

/// <summary>
/// Allows Lane B (App lifecycle/DI host) and Lane C (UI/ViewModels) to register their own
/// classes without modifying each other's files.
/// </summary>
public interface IUiServiceRegistrar
{
    static abstract void RegisterUiServices(IServiceCollection services);
}
