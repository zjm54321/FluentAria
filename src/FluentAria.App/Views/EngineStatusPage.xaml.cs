using FluentAria.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml.Controls;

namespace FluentAria.App.Views;

public sealed partial class EngineStatusPage : Page
{
    public EngineStatusViewModel ViewModel { get; }

    public EngineStatusPage()
    {
        ViewModel = App.Services.GetRequiredService<EngineStatusViewModel>();
        InitializeComponent();
    }
}
