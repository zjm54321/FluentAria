using FluentAria.App.Contracts;
using FluentAria.App.Services;
using FluentAria.Core.Contracts;
using FluentAria.Core.DependencyInjection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Serilog;

namespace FluentAria.App;

public partial class App : Application
{
    private MainWindow? _window;
    private DispatcherQueue? _dispatcher;
    private ServiceProvider? _serviceProvider;
    private Task? _exitTask;

    public new static App Current => (App)Application.Current;
    public static IServiceProvider Services { get; private set; } = null!;
    public MainWindow? MainWindow => _window;
    internal bool IsExiting { get; private set; }
    internal bool CanCloseWindow { get; private set; }

    public App()
    {
        ConfigureLogging();
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        UnhandledException += OnUiUnhandledException;
        InitializeComponent();
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        _dispatcher = DispatcherQueue.GetForCurrentThread();
        try
        {
            if (!await BecomePrimaryInstanceAsync())
            {
                Exit();
                return;
            }

            ConfigureServices();
            await Services.GetRequiredService<ISettingsStore>().LoadAsync();
            WindowPersistenceStore.Initialize();
            Services.GetRequiredService<INotificationAndSoundService>().Initialize();
            _window = new MainWindow();
            RouteInitialAndPendingActivations();
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "FluentAria startup failed");
            await RequestExitAsync();
        }
    }

    private static void ConfigureLogging()
    {
        var logDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "FluentAria", "logs");
        Directory.CreateDirectory(logDirectory);
        Log.Logger = new LoggerConfiguration().MinimumLevel.Information()
            .WriteTo.File(Path.Combine(logDirectory, "fluentaria-.log"),
                rollingInterval: RollingInterval.Day, retainedFileCountLimit: 7,
                flushToDiskInterval: TimeSpan.FromSeconds(2), shared: true)
            .CreateLogger();
        Log.Information("FluentAria starting (PID={Pid})", Environment.ProcessId);
    }

    private static void OnDomainUnhandledException(object sender, System.UnhandledExceptionEventArgs args)
    {
        Log.Error(args.ExceptionObject as Exception,
            "Unhandled application exception (IsTerminating={IsTerminating}): {ExceptionObject}",
            args.IsTerminating, args.ExceptionObject);
        if (args.IsTerminating) Log.CloseAndFlush();
    }

    private static void OnUiUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs args)
    {
        Log.Error(args.Exception, "Unhandled UI exception: {Message}", args.Message);
    }

    private void ConfigureServices()
    {
        var services = new ServiceCollection();
        services.AddLogging(builder => builder.AddSerilog(dispose: true));
        services.AddFluentAriaCore();
        services.AddSingleton<IAppThemeService, AppThemeService>();
        services.AddSingleton<ITrayService, TrayService>();
        services.AddSingleton<INotificationAndSoundService, NotificationAndSoundService>();
        services.AddSingleton<ITaskbarProgressService, TaskbarProgressService>();
        services.AddSingleton<IActivationQueueService, ActivationQueueService>();
        ViewModels.UiModule.Register(services);
        _serviceProvider = services.BuildServiceProvider();
        Services = _serviceProvider;
    }

    public Task RequestExitAsync()
    {
        if (_dispatcher is not null && !_dispatcher.HasThreadAccess)
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            if (!_dispatcher.TryEnqueue(async () =>
            {
                try { await RequestExitAsync(); completion.SetResult(); }
                catch (Exception ex) { completion.SetException(ex); }
            })) completion.SetResult();
            return completion.Task;
        }
        if (_exitTask is not null) return _exitTask;
        IsExiting = true;
        _exitTask = ExitCoreAsync();
        return _exitTask;
    }

    private async Task ExitCoreAsync()
    {
        if (_primaryInstance is not null) _primaryInstance.Activated -= OnRedirectedActivation;
        if (_serviceProvider is not null)
        {
            DisposeService<ITrayService>();
            DisposeService<ITaskbarProgressService>();
            DisposeService<INotificationAndSoundService>();
            DisposeService<IPowerManagementService>();
            try { await _serviceProvider.GetRequiredService<IAria2EngineManager>().StopAsync(); }
            catch (Exception ex) { Log.Warning(ex, "Unable to stop the aria2 engine cleanly"); }
            if (_serviceProvider.GetService<IAppThemeService>() is IDisposable theme) theme.Dispose();
        }

        CanCloseWindow = true;
        try { _window?.Close(); }
        catch (Exception ex) { Log.Debug(ex, "Unable to close the main window"); }
        WindowPersistenceStore.Save();
        if (_serviceProvider is not null)
        {
            try { await _serviceProvider.DisposeAsync(); }
            catch (Exception ex) { Log.Debug(ex, "Unable to dispose all application services"); }
        }
        Log.CloseAndFlush();
        Exit();
    }

    private void DisposeService<T>() where T : class, IDisposable
    {
        try { _serviceProvider?.GetService<T>()?.Dispose(); }
        catch (Exception ex) { Log.Debug(ex, "Unable to dispose {Service}", typeof(T).Name); }
    }
}
