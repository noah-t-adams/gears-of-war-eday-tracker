using System.Globalization;
using EDayTracker.Core;
using Microsoft.UI.Xaml.Controls;

namespace EDayTracker;

internal sealed record CampaignFilters(CampaignItemKind? Kind, int Act, string? Chapter, bool ShowFound, bool ShowUnverified)
{
    internal bool Matches(CampaignItem item) =>
        (Kind is null || item.Kind == Kind) &&
        (Act == 0 || item.Act == Act.ToString(CultureInfo.InvariantCulture));
}

public sealed partial class CampaignFiltersDialog : ContentDialog
{
    private static readonly CampaignItemKind[] Kinds = Enum.GetValues<CampaignItemKind>();
    private readonly IReadOnlyList<CampaignItem> items;
    private ChapterOption[] chapters = [];

    internal CampaignFiltersDialog(IReadOnlyList<CampaignItem> items, CampaignFilters current)
    {
        InitializeComponent();
        this.items = items;
        ItemType.ItemsSource = new[] { "All item types" }.Concat(Kinds.Select(CatalogLabels.For)).ToArray();
        ItemType.SelectedIndex = current.Kind is { } kind ? Array.IndexOf(Kinds, kind) + 1 : 0;
        Act.ItemsSource = new[] { "All acts" }.Concat(Enumerable.Range(1, 5).Select(act => $"Act {act}")).ToArray();
        Act.SelectedIndex = current.Act;
        ShowFound.IsChecked = current.ShowFound;
        ShowUnverified.IsChecked = current.ShowUnverified;
        UpdateChapters(current.Chapter);
        ItemType.SelectionChanged += ScopeChanged;
        Act.SelectionChanged += ScopeChanged;
    }

    internal CampaignFilters Selection => new(
        ItemType.SelectedIndex > 0 ? Kinds[ItemType.SelectedIndex - 1] : null,
        Math.Max(0, Act.SelectedIndex),
        Chapter.SelectedIndex >= 0 ? chapters[Chapter.SelectedIndex].Id : null,
        ShowFound.IsChecked == true,
        ShowUnverified.IsChecked == true);

    private void ScopeChanged(object sender, SelectionChangedEventArgs e) => UpdateChapters(Selection.Chapter);

    private void UpdateChapters(string? selected)
    {
        var scope = Selection;
        chapters = [new(null, "All chapters"), .. items.Where(scope.Matches)
            .GroupBy(item => item.Chapter)
            .OrderBy(group => group.Key, StringComparer.Ordinal)
            .Select(group => new ChapterOption(group.Key, $"{group.Key} · {group.First().ChapterName}"))];
        Chapter.ItemsSource = chapters.Select(chapter => chapter.Label).ToArray();
        Chapter.SelectedIndex = Math.Max(0, Array.FindIndex(chapters, chapter => chapter.Id == selected));
    }

    private sealed record ChapterOption(string? Id, string Label);
}
