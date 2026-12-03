using System.ComponentModel;
using FluentAria.App.ViewModels;
using FluentAria.Core.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;

namespace FluentAria.App.Views;

public sealed partial class TasksPage : Page
{
    private double _lastDetailHeight = 290;
    private bool _syncingSelection;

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
            SyncDetailDrawerVisibility();
        else if (e.PropertyName == nameof(MainViewModel.SelectedDetailTabIndex))
            SyncDetailTabVisibility();
    }

    private void SyncDetailDrawerVisibility()
    {
        if (ViewModel.IsDetailPaneOpen)
        {
            DetailSplitter.Visibility = Visibility.Visible;
            DetailDrawerBorder.Visibility = Visibility.Visible;
            DetailRowDefinition.MinHeight = 180;
            DetailRowDefinition.Height = new GridLength(Math.Max(200, _lastDetailHeight), GridUnitType.Pixel);
        }
        else
        {
            if (DetailRowDefinition.ActualHeight >= 180)
                _lastDetailHeight = DetailRowDefinition.ActualHeight;
            DetailRowDefinition.MinHeight = 0;
            DetailRowDefinition.Height = new GridLength(0, GridUnitType.Pixel);
            DetailSplitter.Visibility = Visibility.Collapsed;
            DetailDrawerBorder.Visibility = Visibility.Collapsed;
        }
    }

    private void OnDetailTabSelectionChanged(object sender, SelectionChangedEventArgs e) => SyncDetailTabVisibility();

    private void SyncDetailTabVisibility()
    {
        if (OverviewPanel is null) return;
        var tab = ViewModel.SelectedDetailTabIndex;
        OverviewPanel.Visibility = tab == 0 ? Visibility.Visible : Visibility.Collapsed;
        PiecesPanel.Visibility = tab == 1 ? Visibility.Visible : Visibility.Collapsed;
        FilesPanel.Visibility = tab == 2 ? Visibility.Visible : Visibility.Collapsed;
        ConnectionsPanel.Visibility = tab == 3 ? Visibility.Visible : Visibility.Collapsed;
        OptionsPanel.Visibility = tab == 4 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnTasksSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_syncingSelection) return;
        var selected = TasksListView.SelectedItems.OfType<TaskItemViewModel>().ToList();
        ViewModel.UpdateSelectedTasks(selected);
    }

    private void OnTaskDoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
    {
        if ((e.OriginalSource as FrameworkElement)?.DataContext is TaskItemViewModel item)
            ViewModel.OpenTaskDetails(item);
        else if (ViewModel.SelectedTask is { } selected)
            ViewModel.OpenTaskDetails(selected);
    }

    private async void OnRemoveSelectedClick(object sender, RoutedEventArgs e)
    {
        await RemoveSelectedWithConfirmAsync();
    }

    private async Task RemoveSelectedWithConfirmAsync()
    {
        var targets = ViewModel.SelectedTasks.ToList();
        if (targets.Count == 0 && ViewModel.SelectedTask is { } single)
            targets.Add(single);
        await ConfirmAndRemoveAsync(targets);
    }

    private async Task ConfirmAndRemoveAsync(IReadOnlyList<TaskItemViewModel> targets)
    {
        if (targets.Count == 0) return;
        if (ViewModel.ConfirmTaskRemoval && XamlRoot is not null)
        {
            if (VisualTreeHelper.GetOpenPopupsForXamlRoot(XamlRoot).Any(p => p.Child is ContentDialog))
                return;

            var msg = targets.Count == 1
                ? $"确定要移除任务“{targets[0].Title}”吗？"
                : $"确定要移除选中的 {targets.Count} 个任务吗？";
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = "确认移除任务",
                Content = msg,
                PrimaryButtonText = "移除",
                CloseButtonText = "取消",
                DefaultButton = ContentDialogButton.Close
            };
            var result = await dialog.ShowAsync();
            if (result != ContentDialogResult.Primary) return;
        }
        await ViewModel.RemoveTasksAsync(targets);
    }

    private void OnToggleSelectAllClick(object sender, RoutedEventArgs e)
    {
        _syncingSelection = true;
        try
        {
            if (TasksListView.SelectedItems.Count == ViewModel.VisibleTasks.Count && ViewModel.VisibleTasks.Count > 0)
            {
                TasksListView.SelectedItems.Clear();
            }
            else
            {
                TasksListView.SelectAll();
            }
        }
        finally
        {
            _syncingSelection = false;
        }
        ViewModel.UpdateSelectedTasks(TasksListView.SelectedItems.OfType<TaskItemViewModel>().ToList());
    }

    private void OnClearSelectionClick(object sender, RoutedEventArgs e)
    {
        TasksListView.SelectedItems.Clear();
    }

    private void OnSelectAllFailedClick(object sender, RoutedEventArgs e) => SelectByStatus(DownloadTaskStatus.Error);
    private void OnSelectAllCompletedClick(object sender, RoutedEventArgs e) => SelectByStatus(DownloadTaskStatus.Complete);

    private void SelectByStatus(DownloadTaskStatus status)
    {
        _syncingSelection = true;
        try
        {
            TasksListView.SelectedItems.Clear();
            foreach (var item in ViewModel.VisibleTasks.Where(t => t.Status == status))
                TasksListView.SelectedItems.Add(item);
        }
        finally
        {
            _syncingSelection = false;
        }
        ViewModel.UpdateSelectedTasks(TasksListView.SelectedItems.OfType<TaskItemViewModel>().ToList());
    }

    private void OnSortMenuClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag } && Enum.TryParse<TaskSortField>(tag, out var field))
            ViewModel.SetSort(field);
    }

    private void OnSortDirectionClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string tag })
            ViewModel.SetSort(ViewModel.SortField, descending: tag == "Desc");
    }

    private void OnTaskContextFlyoutOpening(object sender, object e)
    {
        var primary = ViewModel.SelectedTask ?? ViewModel.SelectedTasks.FirstOrDefault();
        var hasAny = primary is not null;

        CtxStartItem.Visibility = ViewModel.IsWaitingSection ? Visibility.Visible : Visibility.Collapsed;
        CtxPauseItem.Visibility = !ViewModel.IsCompletedSection ? Visibility.Visible : Visibility.Collapsed;
        CtxRetryItem.Visibility = ViewModel.IsCompletedSection ? Visibility.Visible : Visibility.Collapsed;
        CtxQueueSubMenu.Visibility = ViewModel.IsWaitingSection ? Visibility.Visible : Visibility.Collapsed;

        CtxStartItem.IsEnabled = ViewModel.CanStartSelected;
        CtxPauseItem.IsEnabled = ViewModel.CanPauseSelected;
        CtxRetryItem.IsEnabled = ViewModel.CanRetrySelected;
        CtxQueueSubMenu.IsEnabled = ViewModel.IsWaitingSection && hasAny;
        CtxCopyUriItem.IsEnabled = !string.IsNullOrWhiteSpace(primary?.PrimaryUri);
        CtxCopyMagnetItem.IsEnabled = !string.IsNullOrWhiteSpace(primary?.MagnetLink);
        CtxOpenFolderItem.IsEnabled = primary?.CanOpenFolder ?? false;
        CtxDetailsItem.IsEnabled = hasAny;
        CtxRemoveItem.IsEnabled = hasAny;
    }

    private void OnCtxStartClick(object sender, RoutedEventArgs e) => ViewModel.StartSelectedCommand.Execute(null);
    private void OnCtxPauseClick(object sender, RoutedEventArgs e) => ViewModel.PauseSelectedCommand.Execute(null);
    private void OnCtxRetryClick(object sender, RoutedEventArgs e) => ViewModel.RetrySelectedCommand.Execute(null);
    private void OnCtxOpenFolderClick(object sender, RoutedEventArgs e) => ViewModel.OpenTaskFolderCommand.Execute(ViewModel.SelectedTask);
    private void OnCtxDetailsClick(object sender, RoutedEventArgs e) => ViewModel.OpenTaskDetails(ViewModel.SelectedTask);

    private async void OnCtxMoveTopClick(object sender, RoutedEventArgs e)
        => await ViewModel.MoveTaskPositionAsync(ViewModel.SelectedTask, 0, "POS_SET");
    private async void OnCtxMoveUpClick(object sender, RoutedEventArgs e)
        => await ViewModel.MoveTaskPositionAsync(ViewModel.SelectedTask, -1, "POS_CUR");
    private async void OnCtxMoveDownClick(object sender, RoutedEventArgs e)
        => await ViewModel.MoveTaskPositionAsync(ViewModel.SelectedTask, 1, "POS_CUR");
    private async void OnCtxMoveBottomClick(object sender, RoutedEventArgs e)
        => await ViewModel.MoveTaskPositionAsync(ViewModel.SelectedTask, 0, "POS_END");

    private void OnCtxCopyUriClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedTask?.PrimaryUri is { } uri && !string.IsNullOrWhiteSpace(uri))
        {
            CopyText(uri);
            ViewModel.ShowBanner("已复制下载链接。", InfoBarSeverity.Success);
        }
    }

    private void OnCtxCopyMagnetClick(object sender, RoutedEventArgs e)
    {
        if (ViewModel.SelectedTask?.MagnetLink is { } magnet && !string.IsNullOrWhiteSpace(magnet))
        {
            CopyText(magnet);
            ViewModel.ShowBanner("已复制磁力链接。", InfoBarSeverity.Success);
        }
    }

    private void OnOverviewValueRightTapped(object sender, RightTappedRoutedEventArgs e)
    {
        if (sender is not TextBlock tb || string.IsNullOrWhiteSpace(tb.Text) || tb.Text == "—") return;
        var fieldName = tb.Tag as string;
        var value = tb.Text;
        var textToCopy = ViewModel.CopyWithFieldNamePrefix && !string.IsNullOrWhiteSpace(fieldName)
            ? $"{fieldName}: {value}"
            : value;

        var flyout = new MenuFlyout();
        var item = new MenuFlyoutItem { Text = ViewModel.CopyWithFieldNamePrefix ? $"复制 ({fieldName})" : "复制值" };
        item.Click += (_, _) => CopyText(textToCopy);
        flyout.Items.Add(item);
        flyout.ShowAt(tb, e.GetPosition(tb));
    }

    private void OnApplyExtensionFilterClick(object sender, RoutedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(ExtFilterBox.Text))
            ViewModel.FilterDetailFilesByExtension(ExtFilterBox.Text);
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

    private void OnInlineRetryClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TaskItemViewModel item)
            ViewModel.RetryTaskCommand.Execute(item);
    }

    private void OnInlineOpenFolderClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TaskItemViewModel item)
            ViewModel.OpenTaskFolderCommand.Execute(item);
    }

    private void OnInlineDetailsClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TaskItemViewModel item)
            ViewModel.OpenTaskDetails(item);
    }

    private async void OnInlineRemoveClick(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is TaskItemViewModel item)
            await ConfirmAndRemoveAsync(new[] { item });
    }

    private static void CopyText(string text)
    {
        var dp = new DataPackage();
        dp.SetText(text);
        Clipboard.SetContent(dp);
    }
}
