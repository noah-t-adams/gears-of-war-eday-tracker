using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using TextFieldParser = Microsoft.VisualBasic.FileIO.TextFieldParser;

namespace EDayTracker;

internal sealed record Collectible(string Id, string Chapter, string ChapterName, string Item, Uri MapUrl)
{
    public string ChapterLabel => $"{Chapter} · {ChapterName}";
}

internal sealed record AuditResult(int Collected, int Total, IReadOnlyList<Collectible> Missing, DateTime LastWritten);

internal static class CollectibleAudit
{
    private const int CatalogSize = 140;
    private const string AccountClass = "/Script/TCAccountProgress.TCAccountProgressSubsystem";
    private static readonly Regex ArrayHeader = new(
        @"CollectibleStates\x00\x0E\x00\x00\x00ArrayProperty\x00(?<size>.{4})\x0F\x00\x00\x00StructProperty\x00\x03\x00\x00\x00\x00(?<count>.{4})",
        RegexOptions.Singleline);
    private static readonly Regex CollectibleRecord = new(
        @"UniqueID\x00.{4}StructProperty\x00.{8}ScriptStruct /Script/CoreUObject\.Guid\x00\x01\x10\x00\x00\x00(?<id>.{16})" +
        @".{0,100}?CompletionStatus\x00.{4}IntProperty\x00.{8}int32\x00\x01\x04\x00\x00\x00(?<status>.{4})",
        RegexOptions.Singleline);
    private static readonly Lazy<Dictionary<string, Collectible>> Catalog = new(LoadCatalog);

    public static AuditResult Scan(string? selectedFile)
    {
        var save = selectedFile is null
            ? FindGamePassSave()
            : ReadSave(selectedFile) ?? throw new InvalidDataException("That file isn't an E-Day account progress save. Choose the account save file.");

        var catalog = Catalog.Value;
        var collected = ReadCollectedIds(save, catalog);
        var missing = catalog.Values.Where(item => !collected.Contains(item.Id))
            .OrderBy(item => item.Chapter, StringComparer.Ordinal)
            .ThenBy(item => item.Item, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        return new AuditResult(collected.Count, catalog.Count, missing, save.LastWritten);
    }

    private static SaveSnapshot FindGamePassSave()
    {
        var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            @"Packages\Microsoft.Fairlightbasegame_8wekyb3d8bbwe\SystemAppData\wgs");
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException("No local Game Pass save folder found. Sync the game once or choose a saved copy.");

        var saves = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Where(path => !Path.GetFileName(path).StartsWith("container", StringComparison.OrdinalIgnoreCase))
            .Select(ReadSave)
            .OfType<SaveSnapshot>()
            .Take(2)
            .ToArray();

        return saves.Length switch
        {
            0 => throw new FileNotFoundException("No local E-Day account save found. Sync the game once or choose a saved copy."),
            1 => saves[0],
            _ => throw new InvalidDataException("More than one E-Day account save was found. Choose the account save you want to scan.")
        };
    }

    private static SaveSnapshot? ReadSave(string path)
    {
        var file = new FileInfo(path);
        var lastWritten = file.LastWriteTimeUtc;
        byte[] bytes;
        using (var input = file.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            if (input.Length < 4)
                return null;

            Span<byte> signature = stackalloc byte[4];
            input.ReadExactly(signature);
            if (!signature.SequenceEqual("GVAS"u8))
                return null;

            bytes = new byte[checked((int)input.Length)];
            signature.CopyTo(bytes);
            input.ReadExactly(bytes.AsSpan(4));
        }

        // Latin-1 maintains one character per byte so tag matches are valid offsets.
        var data = Encoding.Latin1.GetString(bytes);
        if (!data.Contains(AccountClass, StringComparison.Ordinal))
            return null;

        file.Refresh();
        if (!file.Exists || file.Length != bytes.Length || file.LastWriteTimeUtc != lastWritten)
            throw new IOException("The game updated its save during the scan. Refresh once the save finishes.");

        return new SaveSnapshot(bytes, data, lastWritten.ToLocalTime());
    }

    private static HashSet<string> ReadCollectedIds(SaveSnapshot save, Dictionary<string, Collectible> catalog)
    {
        var header = ArrayHeader.Match(save.Data);
        if (!header.Success)
            throw new InvalidDataException("The account save uses an unrecognized collectible format.");

        var start = header.Groups["count"].Index;
        var size = BitConverter.ToInt32(save.Bytes, header.Groups["size"].Index);
        var count = BitConverter.ToInt32(save.Bytes, start);
        if (size < sizeof(int) || size > save.Bytes.Length - start || count < 0)
            throw new InvalidDataException("The collectible data is incomplete or malformed. Wait for the game to finish saving, then refresh.");

        var records = CollectibleRecord.Matches(save.Data.Substring(start, size));
        if (records.Count != count)
            throw new InvalidDataException($"Expected {count} collectible records but decoded {records.Count}. The save format may have changed.");

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var collected = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match record in records)
        {
            var id = Convert.ToHexString(save.Bytes.AsSpan(start + record.Groups["id"].Index, 16));
            var status = BitConverter.ToInt32(save.Bytes, start + record.Groups["status"].Index);
            if (!seen.Add(id) || status is not (0 or 1))
                throw new InvalidDataException("The account save contains a duplicate collectible or unrecognized status.");
            if (!catalog.ContainsKey(id))
                throw new InvalidDataException("The account save contains an item missing from the bundled catalog. The campaign catalog may have changed.");
            if (status == 1)
                collected.Add(id);
        }
        return collected;
    }

    private static Dictionary<string, Collectible> LoadCatalog()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("EDayTracker.Catalog.csv")
            ?? throw new InvalidDataException("The bundled campaign catalog is missing.");
        using var csv = new TextFieldParser(stream, Encoding.UTF8);
        csv.SetDelimiters(",");
        var expectedHeader = new[] { "Id", "Chapter", "ChapterName", "Item", "MapUrl" };
        if (csv.ReadFields()?.SequenceEqual(expectedHeader) != true)
            throw new InvalidDataException("The bundled campaign catalog has an unexpected header.");

        var catalog = new Dictionary<string, Collectible>(StringComparer.Ordinal);
        while (!csv.EndOfData)
        {
            var fields = csv.ReadFields();
            if (fields is not { Length: 5 } || fields.Any(string.IsNullOrWhiteSpace) ||
                !Regex.IsMatch(fields[0], "^[0-9A-F]{32}$") ||
                !Uri.TryCreate(fields[4], UriKind.Absolute, out var mapUrl) ||
                mapUrl.Scheme != Uri.UriSchemeHttps || mapUrl.Host != "edaynetwork.com")
                throw new InvalidDataException("The bundled campaign catalog contains an invalid entry.");

            var item = new Collectible(fields[0], fields[1], fields[2], fields[3], mapUrl);
            if (!catalog.TryAdd(item.Id, item))
                throw new InvalidDataException("The bundled campaign catalog contains a duplicate ID.");
        }
        if (catalog.Count != CatalogSize)
            throw new InvalidDataException("The bundled campaign catalog must contain 140 unique collectibles.");
        return catalog;
    }

    private sealed record SaveSnapshot(byte[] Bytes, string Data, DateTime LastWritten);
}
