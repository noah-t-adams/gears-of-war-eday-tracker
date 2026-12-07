# E-Day Campaign Tracker

An unofficial Windows tool for tracking campaign cleanup in *Gears of War: E-Day*. Items are grouped by act and chapter and have a link to their location.

| Category | Items | Progress source |
| --- | ---: | --- |
| Collectibles | 140 | Account progress save |
| Hard Cases | 125 | Reward grants in the global campaign save |
| Side Quests (Secondary Objectives) | 17 | Reward grants in the global campaign save |

## Use the tracker

Run `EDayTracker.exe` on Windows x64. The tracker opens synced Xbox app / PC Game Pass saves read-only. **Choose save** next to **Refresh** opens the save source dialog, where you can use Xbox app saves or browse for Windows account and global campaign save files.

The list opens on items confirmed remaining. Use **Filters** to narrow the view by item type, act, or chapter. Turn on **Show found** to include completed items or **Show unverified** to display locations without save-backed progress. The percentage beside the title shows confirmed finds as a share of all 282 cataloged items.

## Build and test

Use Windows x64, Visual Studio 2026 with the **WinUI application development** workload, and the .NET 10 SDK specified in [global.json](global.json). Open [EDayTracker.sln](EDayTracker.sln) and select **Debug | x64** for development.

From the repository root:

```powershell
dotnet build EDayTracker.sln --configuration Debug -p:Platform=x64
dotnet test --project tests/EDayTracker.Core.Tests/EDayTracker.Core.Tests.csproj --configuration Release
dotnet publish src/EDayTracker/EDayTracker.csproj --configuration Release -p:Platform=x64 --output outputs
```

The Release command produces `outputs/EDayTracker.exe`. The tests use synthetic saves. The [standalone PowerShell audit](tools/Find-EDayCollectibles.ps1) covers standard collectibles.

## Credits

The collectible and reward record identifiers come from the Windows game. Hard Case reward labels and map links were cross-checked with the [Emergence Network collectible map](https://edaynetwork.com/collectibles-map). Some locations link directly to chapter walkthroughs.
