using System.ComponentModel;
using FluentAria.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FluentAria.App.Views;

public sealed partial class TasksPage : Page
{
    private double _lastDetailHeight = 270;

    public MainViewModel ViewModel { get; }

    public TasksPage()
    {
        ViewModel = App.Services.GetRequiredService<MainViewModel>();
        InitializeComponent();

        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged += OnViewModelPropertyChanged;
        SyncDetailDrawerVisibility();
        SyncDetailTabVisibility();
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        ViewModel.PropertyChanged -= OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.IsDetailPaneOpen))
        {
            SyncDetailDrawerVisibility();
        }
        else if (e.PropertyName == nameof(MainViewModel.SelectedDetailTabIndex))
        {
            SyncDetailTabVisibility();
        }
    }

    private void SyncDetailDrawerVisibility()
    {
        if (ViewModel.IsDetailPaneOpen)
        {
            DetailSplitter.Visibility = Visibility.Visible;
            DetailDrawerBorder.Visibility = Visibility.Visible;
            DetailRowDefinition.MinHeight = 160;
            DetailRowDefinition.Height = new GridLength(Math.Max(180, _lastDetailHeight), GridUnitType.Pixel);
        }
        else
        {
            if (DetailRowDefinition.ActualHeight >= 160)
                _lastDetailHeight = DetailRowDefinition.ActualHeight;
            DetailRowDefinition.MinHeight = 0;
            DetailRowDefinition.Height = new GridLength(0, GridUnitType.Pixel);
            DetailSplitter.Visibility = Visibility.Collapsed;
            DetailDrawerBorder.Visibility = Visibility.Collapsed;
        }
    }

    private void OnDetailTabSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        SyncDetailTabVisibility();
    }

    private void SyncDetailTabVisibility()
    {
        if (OverviewPanel is null) return;
        var tab = ViewModel.SelectedDetailTabIndex;
        OverviewPanel.Visibility = tab == 0 ? Visibility.Visible : Visibility.Collapsed;
        FilesPanel.Visibility = tab == 1 ? Visibility.Visible : Visibility.Collapsed;
        ConnectionsPanel.Visibility = tab == 2 ? Visibility.Visible : Visibility.Collapsed;
        OptionsPanel.Visibility = tab == 3 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnInlinePauseClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TaskItemViewModel item)
            ViewModel.PauseTaskCommand.Execute(item);
    }

    private void OnInlineResumeClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TaskItemViewModel item)
            ViewModel.ResumeTaskCommand.Execute(item);
    }

    private void OnInlineOpenFolderClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TaskItemViewModel item)
            ViewModel.OpenTaskFolderCommand.Execute(item);
    }

    private void OnInlineRemoveClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TaskItemViewModel item)
            ViewModel.RemoveTaskCommand.Execute(item);
    }
}
