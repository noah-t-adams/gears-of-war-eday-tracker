# E-Day Collectible Tracker

An unofficial Windows tool that reads your *Gears of War: E-Day* campaign save and shows which of the 140 standard collectibles you’re missing. Filter by chapter and open a map link for each item.

## Use the tracker

Run `EDayTracker.exe` on Windows x64. The app looks for a synced Xbox app / PC Game Pass save. You can also select a local account progress save with **Choose save**. Use **Refresh** after the game saves your progress. The tracker opens saves read-only.

## Build and test

Use Windows x64, Visual Studio 2026 with the **WinUI application development** workload, and the .NET 10 SDK specified in [global.json](global.json). Open [EDayTracker.sln](EDayTracker.sln) and select **Debug | x64** for development.

From the repository root:

```powershell
dotnet build EDayTracker.sln --configuration Debug -p:Platform=x64
dotnet test --project tests/EDayTracker.Core.Tests/EDayTracker.Core.Tests.csproj --configuration Release
dotnet publish src/EDayTracker/EDayTracker.csproj --configuration Release -p:Platform=x64 --output outputs
```

The Release command produces `outputs/EDayTracker.exe`. The tests use synthetic saves. You can also run [the standalone PowerShell audit](tools/Find-EDayCollectibles.ps1) with `./tools/Find-EDayCollectibles.ps1`.

## Credits

The catalog uses collectible names and identifiers from the Windows game. Location links point to the [Emergence Network collectible map](https://edaynetwork.com/collectibles-map).
