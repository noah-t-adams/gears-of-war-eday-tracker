using System.IO;
using System.Runtime.InteropServices;
using EDayTracker.Core;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;
using Windows.Graphics;
using Windows.System;

namespace EDayTracker;

public sealed partial class MainWindow : Window
{
    private List<ChapterOption> chapters = [new(null, "All chapters")];
    private string? selectedSave;
    private AuditResult? result;
    private bool scanning;

    public MainWindow()
    {
        InitializeComponent();
        Title = "E-Day Collectible Tracker";
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(TrackerTitleBar);
        PositionWindow();
        SetChapterOptions([]);
    }

    private void PositionWindow()
    {
        var area = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var dpi = GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
        var scale = dpi == 0 ? 1.0 : dpi / 96.0;
        int Pixels(int size) => (int)Math.Round(size * scale);

        var width = Math.Min(Pixels(1040), area.Width);
        var height = Math.Min(Pixels(792), area.Height);
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - width) / 2,
            area.Y + (area.Height - height) / 2, width, height));

        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            presenter.PreferredMinimumWidth = Math.Min(width, Pixels(680));
            presenter.PreferredMinimumHeight = Math.Min(height, Pixels(510));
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

    private async void BrowseClicked(object sender, RoutedEventArgs e)
    {
        SetSaveActionsEnabled(false);
        PickFileResult? picked;
        try
        {
            var picker = new FileOpenPicker(AppWindow.Id)
            {
                CommitButtonText = "Choose save",
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SettingsIdentifier = "EDayAccountSave"
            };
            picker.FileTypeFilter.Add("*");
            picked = await picker.PickSingleFileAsync();
        }
        catch (Exception error) when (error is COMException or InvalidOperationException)
        {
            ShowError("The file picker could not open", error.Message);
            return;
        }
        finally
        {
            SetSaveActionsEnabled(true);
        }

        if (picked is null)
            return;

        selectedSave = picked.Path;
        await RefreshAsync();
    }

    private async void GamePassClicked(object sender, RoutedEventArgs e)
    {
        selectedSave = null;
        await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        if (scanning)
            return;

        var previousChapter = SelectedChapterId;
        var source = selectedSave;
        scanning = true;
        SetSaveActionsEnabled(false);
        ChapterFilter.IsEnabled = false;
        GamePassButton.Visibility = source is null ? Visibility.Collapsed : Visibility.Visible;
        SaveSourceText.Text = source is null ? "Xbox / PC Game Pass" : Path.GetFileName(source);
        ToolTipService.SetToolTip(SaveSourceText, source);
        SaveDateText.Text = "Checking save…";
        ErrorBar.IsOpen = false;
        ErrorBar.Visibility = Visibility.Collapsed;
        SetListMessage("Reading your campaign save…", isLoading: true);

        try
        {
            var audit = await Task.Run(() => CollectibleAudit.Scan(source));
            result = audit;
            CollectedText.Text = $"{audit.Collected} / {audit.Total}";
            MissingText.Text = audit.Missing.Count.ToString();
            CollectionProgress.Maximum = audit.Total;
            CollectionProgress.Value = audit.Collected;
            SaveDateText.Text = $"Saved {audit.LastWritten:g}";
            SetChapterOptions(audit.Missing, previousChapter);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException)
        {
            result = null;
            CollectedText.Text = "—";
            MissingText.Text = "—";
            SaveDateText.Text = "Save unavailable";
            CollectionProgress.Value = 0;
            SetChapterOptions([]);
            SetListMessage("A campaign save is needed to show missing collectibles.");
            ShowError("Save could not be opened", error.Message);
        }
        finally
        {
            scanning = false;
            SetSaveActionsEnabled(true);
            ChapterFilter.IsEnabled = chapters.Count > 1;
        }

        ShowMissing();
    }

    private string? SelectedChapterId
    {
        get
        {
            var index = ChapterFilter.SelectedIndex;
            return index >= 0 && index < chapters.Count ? chapters[index].Id : null;
        }
    }

    private void SetChapterOptions(IReadOnlyList<Collectible> missing, string? previousChapter = null)
    {
        chapters = [new(null, "All chapters")];
        chapters.AddRange(missing.GroupBy(item => item.Chapter)
            .Select(group => new ChapterOption(group.Key, $"{group.First().ChapterLabel} ({group.Count()})")));
        ChapterFilter.ItemsSource = chapters.Select(chapter => chapter.Label).ToArray();
        ChapterFilter.SelectedIndex = Math.Max(0, chapters.FindIndex(chapter => chapter.Id == previousChapter));
    }

    private void ChapterChanged(object sender, SelectionChangedEventArgs e) => ShowMissing();

    private void ShowMissing()
    {
        if (scanning || result is not { } audit)
            return;

        if (audit.Missing.Count == 0)
        {
            SetListMessage($"All {audit.Total} campaign collectibles are recorded.");
            return;
        }

        var chapterId = SelectedChapterId;
        var displayed = chapterId is null ? audit.Missing : audit.Missing.Where(item => item.Chapter == chapterId).ToArray();
        ResultsCountText.Text = chapterId is null ? "" : $"Showing {displayed.Count} of {audit.Missing.Count}";
        ResultsCountText.Visibility = chapterId is null ? Visibility.Collapsed : Visibility.Visible;
        ScanProgress.IsActive = false;
        ListPlaceholder.Visibility = Visibility.Collapsed;
        MissingList.Visibility = Visibility.Visible;
        MissingList.ItemsSource = displayed;
        MissingList.ScrollIntoView(displayed[0]);
    }

    private void SetListMessage(string message, bool isLoading = false)
    {
        ResultsCountText.Visibility = Visibility.Collapsed;
        MissingList.Visibility = Visibility.Collapsed;
        MissingList.ItemsSource = null;
        ListMessage.Text = message;
        ScanProgress.IsActive = isLoading;
        ScanProgress.Visibility = isLoading ? Visibility.Visible : Visibility.Collapsed;
        ListPlaceholder.Visibility = Visibility.Visible;
    }

    private void SetSaveActionsEnabled(bool enabled)
    {
        RefreshButton.IsEnabled = enabled;
        BrowseButton.IsEnabled = enabled;
        GamePassButton.IsEnabled = enabled;
    }

    private void ShowError(string title, string message)
    {
        ErrorBar.Title = title;
        ErrorBar.Message = message;
        ErrorBar.Visibility = Visibility.Visible;
        ErrorBar.IsOpen = true;
    }

    private async void MapClicked(object sender, RoutedEventArgs e)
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

        ShowError("Map could not be opened", "Windows could not open this link in your default browser.");
    }

    private sealed record ChapterOption(string? Id, string Label);
}
