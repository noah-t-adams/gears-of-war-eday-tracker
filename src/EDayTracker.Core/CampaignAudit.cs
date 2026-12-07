using System.Text;
using System.Text.RegularExpressions;
using TextFieldParser = Microsoft.VisualBasic.FileIO.TextFieldParser;

namespace EDayTracker.Core;

public enum CampaignItemKind { Collectible, HardCase, SideQuest }

public sealed record CampaignItem(
    CampaignItemKind Kind, string Id, string Chapter, string ChapterName, string Name, string Detail, Uri LocationUrl)
{
    public string Act => Chapter.Split('-')[0];
}

public sealed record CampaignProgressSource(IReadOnlySet<string>? FoundIds, DateTime? LastWritten, string? Error);

public sealed record CampaignProgress(
    IReadOnlyList<CampaignItem> Items, CampaignProgressSource Collectibles, CampaignProgressSource Rewards)
{
    public bool? IsFound(CampaignItem item) => (item.Kind switch
    {
        CampaignItemKind.Collectible => Collectibles.FoundIds,
        CampaignItemKind.HardCase or CampaignItemKind.SideQuest => Rewards.FoundIds,
        _ => null
    })?.Contains(item.Id);
}

public static class CampaignAudit
{
    internal const string GlobalClass = "/Script/FairlightGameFramework.FLGlobalCampaignProgression";

    // Save the serialized map and each reward array boundary before interpreting any GUIDs.
    private static readonly Regex RewardMap = new(
        @"GrantedRewardsByMission\x00\x0C\x00\x00\x00MapProperty\x00(?<size>.{4})\x05\x00\x00\x00TMap\x00\x03\x00\x00\x00\x00",
        RegexOptions.Singleline);
    private static readonly Regex RewardArray = new(
        @"RewardIds\x00\x0E\x00\x00\x00ArrayProperty\x00(?<size>.{4})\x0F\x00\x00\x00StructProperty\x00\x03\x00\x00\x00\x00",
        RegexOptions.Singleline);
    private static readonly Regex RewardArrayTag = new(
        @"RewardIds\x00\x0E\x00\x00\x00ArrayProperty\x00", RegexOptions.CultureInvariant);
    private static readonly Regex RewardGuid = new(
        @"ScriptStruct /Script/CoreUObject\.Guid\x00\x01\x10\x00\x00\x00(?<id>.{16})",
        RegexOptions.Singleline);

    private static readonly Lazy<IReadOnlyList<CampaignItem>> Catalog = new(LoadCatalog);
    public static IReadOnlyList<CampaignItem> Items => Catalog.Value;

    public static CampaignProgress Scan(string? collectibleSave = null, string? campaignSave = null)
    {
        var automatic = collectibleSave is null && campaignSave is null;
        var collectibles = ReadSource(automatic, collectibleSave, CollectibleAudit.AccountClass, "collectible",
            CollectibleAudit.ReadKnownCollectibleIds, out var collectibleProfile);
        var rewards = ReadSource(automatic, campaignSave, GlobalClass, "global campaign progress", ReadRewardIds, out var campaignProfile);

        if (automatic && collectibleProfile is not null && campaignProfile is not null &&
            !string.Equals(collectibleProfile, campaignProfile, StringComparison.OrdinalIgnoreCase))
        {
            var unavailable = new CampaignProgressSource(null, null, "The local saves belong to different Game Pass profiles. Choose the matching files manually.");
            return new CampaignProgress(Items, unavailable, unavailable);
        }

        return new CampaignProgress(Items, collectibles, rewards);
    }

    private static CampaignProgressSource ReadSource(bool automatic, string? path, string saveClass,
        string label, Func<CollectibleAudit.SaveSnapshot, IReadOnlySet<string>> read, out string? profile)
    {
        profile = null;
        if (!automatic && path is null)
            return new CampaignProgressSource(null, null, $"Choose a {label} save to show this progress.");

        try
        {
            var snapshot = automatic
                ? CollectibleAudit.FindGamePassSave(saveClass, label)
                : CollectibleAudit.ReadSave(path!, saveClass)
                    ?? throw new InvalidDataException($"This file is not a {label} save.");
            var foundIds = read(snapshot);
            if (automatic)
            {
                var relativeDirectory = Path.GetDirectoryName(Path.GetRelativePath(CollectibleAudit.GamePassRoot, snapshot.Path));
                profile = relativeDirectory?.Split(Path.DirectorySeparatorChar)[0];
            }
            return new CampaignProgressSource(foundIds, snapshot.LastWritten, null);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException or OverflowException)
        {
            return new CampaignProgressSource(null, null, error.Message);
        }
    }

    private static IReadOnlySet<string> ReadRewardIds(CollectibleAudit.SaveSnapshot snapshot)
    {
        var map = RewardMap.Match(snapshot.Data);
        if (!map.Success)
            throw new InvalidDataException("The campaign save does not contain a recognized granted-reward map.");

        var start = map.Index + map.Length;
        var size = BitConverter.ToInt32(snapshot.Bytes, map.Groups["size"].Index);
        if (size < 0 || size > snapshot.Bytes.Length - start)
            throw new InvalidDataException("The granted-reward map is incomplete or malformed.");

        var payload = snapshot.Data.Substring(start, size);
        var arrays = RewardArray.Matches(payload);
        if (arrays.Count != RewardArrayTag.Matches(payload).Count)
            throw new InvalidDataException("The campaign save contains an unrecognized reward array.");

        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match header in arrays)
        {
            var arrayStart = header.Index + header.Length;
            var arraySize = BitConverter.ToInt32(snapshot.Bytes, start + header.Groups["size"].Index);
            if (arraySize < sizeof(int) || arraySize > payload.Length - arrayStart)
                throw new InvalidDataException("The campaign save contains a truncated reward array.");

            var count = BitConverter.ToInt32(snapshot.Bytes, start + arrayStart);
            var entries = RewardGuid.Matches(payload.Substring(arrayStart, arraySize));
            if (entries.Count != count)
                throw new InvalidDataException("The number of grant records does not match the campaign save.");

            // The same reward can be recorded by more than one mission.
            foreach (Match entry in entries)
                ids.Add(Convert.ToHexString(snapshot.Bytes.AsSpan(start + arrayStart + entry.Groups["id"].Index, 16)));
        }

        return ids;
    }

    private static IReadOnlyList<CampaignItem> LoadCatalog()
    {
        var items = CollectibleAudit.CatalogItems.Select(item => new CampaignItem(CampaignItemKind.Collectible,
            item.Id, item.Chapter, item.ChapterName, item.Item, "", item.MapUrl)).ToList();

        using var stream = typeof(CampaignAudit).Assembly.GetManifestResourceStream("EDayTracker.CampaignItems.csv")
            ?? throw new InvalidDataException("The bundled campaign item catalog is missing.");
        using var csv = new TextFieldParser(stream, Encoding.UTF8);
        csv.SetDelimiters(",");
        string[] expectedHeader = ["Kind", "Id", "Chapter", "ChapterName", "Name", "Detail", "LocationUrl"];
        if (csv.ReadFields()?.SequenceEqual(expectedHeader) != true)
            throw new InvalidDataException("The campaign item catalog has an unexpected header.");

        var ids = items.Select(item => item.Id).ToHashSet(StringComparer.Ordinal);
        while (!csv.EndOfData)
        {
            var fields = csv.ReadFields();
            if (fields is not { Length: 7 } || !Enum.TryParse<CampaignItemKind>(fields[0], out var kind) ||
                kind is not (CampaignItemKind.HardCase or CampaignItemKind.SideQuest) ||
                !Regex.IsMatch(fields[1], "^[0-9A-F]{32}$") ||
                !ids.Add(fields[1]) || !Regex.IsMatch(fields[2], "^[1-5]-[1-6]$") ||
                string.IsNullOrWhiteSpace(fields[3]) || string.IsNullOrWhiteSpace(fields[4]) ||
                !Uri.TryCreate(fields[6], UriKind.Absolute, out var link) || link.Scheme != Uri.UriSchemeHttps)
                throw new InvalidDataException("The bundled campaign item catalog contains an invalid entry.");

            items.Add(new CampaignItem(kind, fields[1], fields[2], fields[3], fields[4], fields[5], link));
        }

        if (items.Count(item => item.Kind == CampaignItemKind.HardCase) != 125 ||
            items.Count(item => item.Kind == CampaignItemKind.SideQuest) != 17)
            throw new InvalidDataException("The bundled campaign item catalog is incomplete.");

        return items.AsReadOnly();
    }
}
