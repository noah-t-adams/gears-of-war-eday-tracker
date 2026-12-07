using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

[assembly: Parallelize(Scope = ExecutionScope.MethodLevel)]

namespace EDayTracker.Core.Tests;

[TestClass]
public sealed class CollectibleAuditTests
{
    private const string HelmetId = "681922AC148913419884B3EBE8E71BDC";
    private const string NewspaperId = "8AFE6E94B750A84897441B11F749D91E";
    private string savePath = string.Empty;

    [TestInitialize]
    public void CreateSaveFile() => savePath = Path.GetTempFileName();

    [TestCleanup]
    public void DeleteSaveFile() => File.Delete(savePath);

    [TestMethod]
    public void ScanReportsMissingItemsAndPreservesTheSave()
    {
        WriteSave([(HelmetId, 1), (NewspaperId, 0)]);
        var originalBytes = File.ReadAllBytes(savePath);

        var audit = CollectibleAudit.Scan(savePath);

        Assert.AreEqual(140, audit.Total);
        Assert.AreEqual(1, audit.Collected);
        Assert.HasCount(139, audit.Missing);
        Assert.IsFalse(audit.Missing.Any(item => item.Id == HelmetId));
        var newspaper = audit.Missing.Single(item => item.Id == NewspaperId);
        Assert.AreEqual("1-1", newspaper.Chapter);
        Assert.AreEqual("Front Page of the Kalona Times", newspaper.Item);
        CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(savePath));
    }

    [TestMethod]
    public void ScanWithNoRecordedItemsReportsTheFullCatalog()
    {
        WriteSave([]);

        var audit = CollectibleAudit.Scan(savePath);

        Assert.AreEqual(0, audit.Collected);
        Assert.HasCount(140, audit.Missing);
    }

    [TestMethod]
    public void ScanRejectsFilesWithoutAnAccountSaveHeader()
    {
        File.WriteAllText(savePath, "Not an account save");

        var error = Assert.ThrowsExactly<InvalidDataException>(() => CollectibleAudit.Scan(savePath));

        StringAssert.Contains(error.Message, "account progress save");
    }

    [TestMethod]
    public void ScanRejectsAnArrayWithMissingRecords()
    {
        WriteSave([(HelmetId, 1)], declaredCount: 2);

        var error = Assert.ThrowsExactly<InvalidDataException>(() => CollectibleAudit.Scan(savePath));

        StringAssert.Contains(error.Message, "Expected 2 collectible records");
    }

    [TestMethod]
    public void ScanRejectsDuplicateCollectibleIds()
    {
        WriteSave([(HelmetId, 1), (HelmetId, 0)]);

        var error = Assert.ThrowsExactly<InvalidDataException>(() => CollectibleAudit.Scan(savePath));

        StringAssert.Contains(error.Message, "duplicate collectible");
    }

    [TestMethod]
    public void ScanRejectsUnsupportedCompletionStatus()
    {
        WriteSave([(HelmetId, 2)]);

        var error = Assert.ThrowsExactly<InvalidDataException>(() => CollectibleAudit.Scan(savePath));

        StringAssert.Contains(error.Message, "unrecognized status");
    }

    [TestMethod]
    public void ScanRejectsAnIdOutsideTheBundledCatalog()
    {
        WriteSave([("00000000000000000000000000000000", 1)]);

        var error = Assert.ThrowsExactly<InvalidDataException>(() => CollectibleAudit.Scan(savePath));

        StringAssert.Contains(error.Message, "missing from the bundled catalog");
    }

    private void WriteSave((string Id, int Status)[] entries, int? declaredCount = null)
    {
        // Encode only the tagged fields the audit reads. The fixture contains no real save data.
        using var payload = new MemoryStream();
        using (var records = new BinaryWriter(payload, Encoding.UTF8, leaveOpen: true))
        {
            foreach (var entry in entries)
            {
                records.Write("UniqueID\0"u8);
                records.Write(0);
                records.Write("StructProperty\0"u8);
                records.Write(0L);
                records.Write("ScriptStruct /Script/CoreUObject.Guid\0"u8);
                records.Write((byte)1);
                records.Write(16);
                records.Write(Convert.FromHexString(entry.Id));
                records.Write("CompletionStatus\0"u8);
                records.Write(0);
                records.Write("IntProperty\0"u8);
                records.Write(0L);
                records.Write("int32\0"u8);
                records.Write((byte)1);
                records.Write(4);
                records.Write(entry.Status);
            }
        }

        using var save = new BinaryWriter(File.Create(savePath));
        save.Write("GVAS"u8);
        save.Write("/Script/TCAccountProgress.TCAccountProgressSubsystem\0"u8);
        save.Write("CollectibleStates\0"u8);
        save.Write(14);
        save.Write("ArrayProperty\0"u8);
        save.Write(checked((int)payload.Length + sizeof(int)));
        save.Write(15);
        save.Write("StructProperty\0"u8);
        save.Write(3);
        save.Write((byte)0);
        save.Write(declaredCount ?? entries.Length);
        payload.Position = 0;
        payload.CopyTo(save.BaseStream);
    }
}
