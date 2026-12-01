using Microsoft.Extensions.DependencyInjection;

namespace FluentAria.App.ViewModels;

public static partial class UiModule
{
    public static partial void Register(IServiceCollection services)
    {
        services.AddSingleton<EngineStatusViewModel>();
        services.AddSingleton<Aria2SettingsViewModel>();
        services.AddSingleton<AppSettingsViewModel>();
        services.AddSingleton<MainViewModel>();
        services.AddTransient<NewTaskViewModel>();
    }
}
