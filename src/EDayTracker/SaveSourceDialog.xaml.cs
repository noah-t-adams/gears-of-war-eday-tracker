using System.IO;
using System.Runtime.InteropServices;
using EDayTracker.Core;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace EDayTracker;

internal sealed record CampaignSaveSelection(string? CollectibleSave, string? CampaignSave)
{
    internal bool UsesGamePass => CollectibleSave is null && CampaignSave is null;
}

public sealed partial class SaveSourceDialog : ContentDialog
{
    private readonly WindowId windowId;
    private readonly CampaignSaveSelection activeSelection;
    private readonly CampaignProgress? progress;
    private string? accountPath;
    private string? campaignPath;
    private bool picking;

    internal SaveSourceDialog(WindowId windowId, CampaignSaveSelection current, CampaignProgress? progress)
    {
        InitializeComponent();
        this.windowId = windowId;
        activeSelection = current;
        this.progress = progress;
        accountPath = current.CollectibleSave;
        campaignPath = current.CampaignSave;
        SaveSource.SelectedIndex = current.UsesGamePass ? 0 : 1;
        SaveSource.SelectionChanged += (_, _) => UpdateControls();
        Closing += (_, args) => args.Cancel = picking;
        UpdateControls();
    }

    internal CampaignSaveSelection Selection => SaveSource.SelectedIndex == 0
        ? new(null, null)
        : new(accountPath, campaignPath);

    private void UpdateControls()
    {
        var automatic = SaveSource.SelectedIndex == 0;
        PlatformDetails.Text = automatic
            ? "Scans E-Day saves synced by the Xbox app on this PC."
            : "Choose E-Day files from the same profile. The account save tracks collectibles and the global campaign save tracks Hard Cases and Side Quests.";
        FileSelection.Visibility = automatic ? Visibility.Collapsed : Visibility.Visible;
        AccountPath.Text = Path.GetFileName(accountPath) ?? "No file selected";
        CampaignPath.Text = Path.GetFileName(campaignPath) ?? "No file selected";
        ToolTipService.SetToolTip(AccountPath, accountPath);
        ToolTipService.SetToolTip(CampaignPath, campaignPath);
        ClearAccountButton.IsEnabled = accountPath is not null;
        ClearCampaignButton.IsEnabled = campaignPath is not null;
        IsPrimaryButtonEnabled = !picking && (automatic || accountPath is not null || campaignPath is not null);

        var readTimes = Selection == activeSelection && progress is not null
            ? new[]
            {
                FormatReadTime("Account save", progress.Collectibles),
                FormatReadTime("Global campaign save", progress.Rewards)
            }.OfType<string>().ToArray()
            : [];
        LastRead.Text = string.Join(Environment.NewLine, readTimes);
        LastRead.Visibility = readTimes.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static string? FormatReadTime(string source, CampaignProgressSource progress) =>
        progress.LastWritten is { } time ? $"{source} last saved {time:g}" : null;

    private async void BrowseAccountClicked(object sender, RoutedEventArgs e) => await BrowseAsync(isAccount: true);

    private async void BrowseCampaignClicked(object sender, RoutedEventArgs e) => await BrowseAsync(isAccount: false);

    private async Task BrowseAsync(bool isAccount)
    {
        if (picking)
            return;

        picking = true;
        IsPrimaryButtonEnabled = false;
        PickerError.IsOpen = false;
        try
        {
            var picker = new FileOpenPicker(windowId)
            {
                CommitButtonText = "Choose save",
                SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                SettingsIdentifier = isAccount ? "EDayAccountSave" : "EDayGlobalCampaignSave"
            };
            picker.FileTypeFilter.Add("*");
            if (await picker.PickSingleFileAsync() is { } picked)
            {
                if (isAccount)
                    accountPath = picked.Path;
                else
                    campaignPath = picked.Path;
            }
        }
        catch (Exception error) when (error is COMException or InvalidOperationException)
        {
            PickerError.Message = error.Message;
            PickerError.IsOpen = true;
        }
        finally
        {
            picking = false;
            UpdateControls();
        }
    }

    private void ClearAccountClicked(object sender, RoutedEventArgs e)
    {
        accountPath = null;
        UpdateControls();
    }

    private void ClearCampaignClicked(object sender, RoutedEventArgs e)
    {
        campaignPath = null;
        UpdateControls();
    }
}
