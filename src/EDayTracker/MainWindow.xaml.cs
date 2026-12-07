using System.IO;
using System.Runtime.InteropServices;
using EDayTracker.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;
using Windows.System;

namespace EDayTracker;

public sealed partial class MainWindow : Window
{
    private const string AppTitle = "E-Day Campaign Tracker";
    private CampaignSaveSelection saveSelection = new(null, null);
    private CampaignFilters filters = new(null, 0, null, ShowFound: false, ShowUnverified: false);
    private CampaignProgress? progress;
    private bool scanning;

    public MainWindow()
    {
        InitializeComponent();
        Title = AppTitle;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TrackerTitleBar);
        PositionWindow();
        ToolTipService.SetToolTip(CompletionText, "Items confirmed found in your saves divided by all campaign items in the tracker.");
    }

    private void PositionWindow()
    {
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var dpi = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
        var scale = dpi == 0 ? 1.0 : dpi / 96.0;
        int Pixels(int size) => (int)Math.Round(size * scale);

        var width = Math.Min(Pixels(1100), area.Width);
        var height = Math.Min(Pixels(840), area.Height);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2,
            area.Y + (area.Height - height) / 2, width, height));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = Math.Min(width, Pixels(730));
            presenter.PreferredMinimumHeight = Math.Min(height, Pixels(540));
        }
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetDpiForWindow(nint windowHandle);

    private async void WindowLoaded(object sender, RoutedEventArgs e)
    {
        Root.Loaded -= WindowLoaded;
        await RefreshAsync();
    }

    private async void RefreshClicked(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async void ChooseSaveClicked(object sender, RoutedEventArgs e)
    {
        if (scanning)
            return;

        ChooseSaveButton.IsEnabled = false;
        var dialog = new SaveSourceDialog(AppWindow.Id, saveSelection, progress) { XamlRoot = Root.XamlRoot };
        try
        {
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                saveSelection = dialog.Selection;
                await RefreshAsync();
            }
        }
        finally
        {
            ChooseSaveButton.IsEnabled = true;
        }
    }

    private async void FilterClicked(object sender, RoutedEventArgs e)
    {
        if (scanning || progress is not { } current)
            return;

        FilterButton.IsEnabled = false;
        var dialog = new CampaignFiltersDialog(current.Items, filters) { XamlRoot = Root.XamlRoot };
        try
        {
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
            {
                filters = dialog.Selection;
                RenderProgress(current);
                CampaignScroll.ChangeView(null, 0, null, disableAnimation: true);
            }
        }
        finally
        {
            FilterButton.IsEnabled = true;
        }
    }

    private async Task RefreshAsync()
    {
        if (scanning)
            return;

        scanning = true;
        RefreshButton.IsEnabled = false;
        ChooseSaveButton.IsEnabled = false;
        FilterButton.IsEnabled = false;
        ActsList.IsEnabled = false;
        StatusBar.IsOpen = false;
        StatusBar.Visibility = Visibility.Collapsed;
        if (progress is null)
        {
            ListMessage.Text = "Reading campaign saves…";
            ScanProgress.IsActive = true;
            ScanProgress.Visibility = Visibility.Visible;
        }

        try
        {
            var selection = saveSelection;
            progress = await Task.Run(() => CampaignAudit.Scan(selection.CollectibleSave, selection.CampaignSave));
            RenderProgress(progress);
            var errors = new[] { progress.Collectibles.Error, progress.Rewards.Error }.OfType<string>().Distinct().ToArray();
            if (errors.Length > 0)
                SetStatus("Some save progress is unavailable", string.Join(" ", errors), InfoBarSeverity.Warning);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException)
        {
            progress = null;
            ActsList.ItemsSource = null;
            CompletionText.Text = "Completion unverified";
            CollectiblesText.Text = HardCasesText.Text = SideQuestsText.Text = "—";
            ListSummaryText.Text = "";
            ListPlaceholder.Visibility = Visibility.Visible;
            ListMessage.Text = "Campaign data could not be loaded.";
            SetStatus("Campaign data could not be loaded", error.Message, InfoBarSeverity.Error);
        }
        finally
        {
            scanning = false;
            ScanProgress.IsActive = false;
            ScanProgress.Visibility = Visibility.Collapsed;
            RefreshButton.IsEnabled = true;
            ChooseSaveButton.IsEnabled = true;
            FilterButton.IsEnabled = progress is not null;
            ActsList.IsEnabled = true;
        }
    }

    private void RenderProgress(CampaignProgress current)
    {
        var rows = current.Items.Select(item => new CampaignItemRow(item, current.IsFound(item))).ToArray();
        var found = rows.Count(row => row.Status == true);
        CompletionText.Text = rows.Any(row => row.Status is not null)
            ? $"{(double)found / rows.Length:0.0%} confirmed complete"
            : "Completion unverified";
        CollectiblesText.Text = FormatTotal(rows, CampaignItemKind.Collectible);
        HardCasesText.Text = FormatTotal(rows, CampaignItemKind.HardCase);
        SideQuestsText.Text = FormatTotal(rows, CampaignItemKind.SideQuest);

        var scoped = rows.Where(row => filters.Matches(row.Item) &&
            (filters.Chapter is null || row.Item.Chapter == filters.Chapter)).ToArray();
        var remaining = scoped.Count(row => row.Status == false);
        var unverified = scoped.Count(row => row.Status is null);
        var scope = filters.Chapter is { } chapter ? $"Chapter {chapter} · " :
            filters.Act > 0 ? $"Act {filters.Act} · " : "";
        if (filters.Kind is { } kind)
            scope += $"{CatalogLabels.For(kind)} · ";

        ListSummaryText.Text = $"{scope}{remaining} remaining";
        if (filters.ShowFound)
            ListSummaryText.Text += $" · {scoped.Count(row => row.Status == true)} found";
        if (unverified > 0)
            ListSummaryText.Text += $" · {unverified} unverified";

        var groups = scoped.GroupBy(row => row.Item.Act)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new CampaignActSection($"Act {group.Key}", group
                .GroupBy(row => row.Item.Chapter)
                .OrderBy(chapterGroup => chapterGroup.Key, StringComparer.Ordinal)
                .Select(MakeChapter)
                .Where(section => section.Rows.Count > 0)
                .ToArray()))
            .Where(group => group.Chapters.Count > 0)
            .ToArray();

        ActsList.ItemsSource = groups;
        ListPlaceholder.Visibility = groups.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (groups.Length == 0)
            ListMessage.Text = unverified > 0 && !filters.ShowUnverified
                ? "No confirmed items remaining here. Use Filters to see unverified items."
                : "No items match these filters.";
    }

    private static string FormatTotal(IEnumerable<CampaignItemRow> rows, CampaignItemKind kind)
    {
        var group = rows.Where(row => row.Item.Kind == kind).ToArray();
        return group.Any(row => row.Status is not null)
            ? $"{group.Count(row => row.Status == true)} / {group.Length}"
            : $"— / {group.Length}";
    }

    private CampaignChapterSection MakeChapter(IEnumerable<CampaignItemRow> rows)
    {
        var all = rows.OrderBy(row => row.Item.Kind).ToArray();
        var first = all[0].Item;
        var unverified = all.Count(row => row.Status is null);
        var summary = $"{all.Count(row => row.Status == false)} remaining";
        if (unverified > 0)
            summary += $" · {unverified} unverified";

        return new CampaignChapterSection($"Chapter {first.Chapter.Split('-')[1]} · {first.ChapterName}",
            summary, all.Where(row => row.Status switch
            {
                true => filters.ShowFound,
                false => true,
                null => filters.ShowUnverified
            }).ToArray());
    }

    private void SetStatus(string title, string message, InfoBarSeverity severity)
    {
        StatusBar.Title = title;
        StatusBar.Message = message;
        StatusBar.Severity = severity;
        StatusBar.Visibility = Visibility.Visible;
        StatusBar.IsOpen = true;
    }

    private void StatusBarClosed(InfoBar sender, InfoBarClosedEventArgs args) => sender.Visibility = Visibility.Collapsed;

    private async void LocationClicked(object sender, RoutedEventArgs e)
    {
        if (sender is not HyperlinkButton { Tag: Uri url })
            return;

        try
        {
            if (await Launcher.LaunchUriAsync(url))
                return;
        }
        catch (Exception error) when (error is COMException or InvalidOperationException)
        {
        }

        SetStatus("Location could not be opened", "Windows could not open the link in your browser.", InfoBarSeverity.Error);
    }
}

public sealed record CampaignActSection(string Title, IReadOnlyList<CampaignChapterSection> Chapters);

public sealed record CampaignChapterSection(string Title, string Summary, IReadOnlyList<CampaignItemRow> Rows);

public sealed record CampaignItemRow(CampaignItem Item, bool? Status)
{
    public string Name => Item.Name;
    public Uri LocationUrl => Item.LocationUrl;
    public string LocationLabel => $"Open location for {Name}";

    public string Subtitle
    {
        get
        {
            var kind = Item.Kind switch
            {
                CampaignItemKind.Collectible => "Collectible",
                CampaignItemKind.HardCase => "Hard Case",
                CampaignItemKind.SideQuest => "Side Quest",
                _ => throw new ArgumentOutOfRangeException(nameof(Item.Kind))
            };
            var state = Status switch { true => "Found", false => "To find", null => "Unverified" };
            return string.IsNullOrEmpty(Item.Detail) ? $"{kind} · {state}" : $"{kind} · {state} · {Item.Detail}";
        }
    }
}

internal static class CatalogLabels
{
    internal static string For(CampaignItemKind kind) => kind switch
    {
        CampaignItemKind.Collectible => "Collectibles",
        CampaignItemKind.HardCase => "Hard Cases",
        CampaignItemKind.SideQuest => "Side Quests",
        _ => throw new ArgumentOutOfRangeException(nameof(kind))
    };
}
