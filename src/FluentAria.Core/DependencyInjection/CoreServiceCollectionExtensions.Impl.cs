using FluentAria.Core.Contracts;
using FluentAria.Core.Engine;
using FluentAria.Core.Persistence;
using FluentAria.Core.Rpc;
using FluentAria.Core.SystemIntegration;
using FluentAria.Core.Torrent;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace FluentAria.Core.DependencyInjection;

public static partial class CoreServiceCollectionExtensions
{
    public static partial IServiceCollection AddFluentAriaCore(this IServiceCollection services)
    {
        services.TryAddSingleton<HttpClient>();
        services.TryAddSingleton<ISettingsStore, JsonSettingsStore>();
        services.TryAddSingleton<IAria2RpcClient, Aria2JsonRpcClient>();
        services.TryAddSingleton<IAria2ReleaseUpdater, Aria2ReleaseUpdater>();
        services.TryAddSingleton<IAria2EngineManager, Aria2EngineManager>();
        services.TryAddSingleton<ITorrentParserService, TorrentParserService>();
        services.TryAddSingleton<IPowerManagementService, PowerManagementService>();
        services.TryAddSingleton<IFileProtocolAssociationService, FileProtocolAssociationService>();
        services.TryAddSingleton<IStartupService, StartupService>();
        services.TryAddSingleton<IProcessMemoryService, ProcessMemoryService>();
        return services;
    }
}
