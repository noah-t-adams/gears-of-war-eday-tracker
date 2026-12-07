using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace EDayTracker.Core.Tests;

[TestClass]
public sealed class CampaignAuditTests
{
    private const string CaseId = "85C09B3359446D4CAFE0B5D63389CB09";
    private const string SideQuestId = "4C78C04636B80B46A42B259B8E7B6F91";
    private string savePath = string.Empty;

    [TestInitialize]
    public void CreateSaveFile() => savePath = Path.GetTempFileName();

    [TestCleanup]
    public void DeleteSaveFile() => File.Delete(savePath);

    [TestMethod]
    public void CampaignCatalogHasTheExpectedTotals()
    {
        var counts = CampaignAudit.Items.GroupBy(item => item.Kind).ToDictionary(group => group.Key, group => group.Count());

        Assert.AreEqual(140, counts[CampaignItemKind.Collectible]);
        Assert.AreEqual(125, counts[CampaignItemKind.HardCase]);
        Assert.AreEqual(17, counts[CampaignItemKind.SideQuest]);
        Assert.HasCount(3, counts);
        Assert.AreEqual("3-3", CampaignAudit.Items.Single(item => item.Id == CaseId).Chapter);
        Assert.AreEqual("Lost in the Park", CampaignAudit.Items.Single(item => item.Id == SideQuestId).Name);
    }

    [TestMethod]
    public void ScanUsesOnlyGrantsInsideTheRewardMap()
    {
        WriteCampaignSave([[CaseId], [CaseId]], afterMap: SideQuestId);
        var before = File.ReadAllBytes(savePath);

        var progress = CampaignAudit.Scan(campaignSave: savePath);

        Assert.IsNull(progress.Rewards.Error);
        Assert.HasCount(1, progress.Rewards.FoundIds!);
        Assert.AreEqual(true, progress.IsFound(progress.Items.Single(item => item.Id == CaseId)));
        Assert.AreEqual(false, progress.IsFound(progress.Items.Single(item => item.Id == SideQuestId)));
        Assert.IsNull(progress.IsFound(progress.Items.First(item => item.Kind == CampaignItemKind.Collectible)));
        CollectionAssert.AreEqual(before, File.ReadAllBytes(savePath));
    }

    [TestMethod]
    public void ScanRecognizesSideQuestGrants()
    {
        WriteCampaignSave([[SideQuestId]]);

        var progress = CampaignAudit.Scan(campaignSave: savePath);

        Assert.AreEqual(true, progress.IsFound(progress.Items.Single(item => item.Id == SideQuestId)));
        Assert.AreEqual(false, progress.IsFound(progress.Items.Single(item => item.Id == CaseId)));
    }

    [TestMethod]
    public void ScanRejectsAnInconsistentRewardCount()
    {
        WriteCampaignSave([[SideQuestId]], invalidCount: true);

        var progress = CampaignAudit.Scan(campaignSave: savePath);

        Assert.IsNull(progress.Rewards.FoundIds);
        StringAssert.Contains(progress.Rewards.Error, "number of grant records");
    }

    private void WriteCampaignSave(string[][] sections, bool invalidCount = false, string? afterMap = null)
    {
        using var payload = new MemoryStream();
        using (var arrays = new BinaryWriter(payload, Encoding.UTF8, leaveOpen: true))
        {
            foreach (var section in sections)
            {
                using var records = new MemoryStream();
                using (var values = new BinaryWriter(records, Encoding.UTF8, leaveOpen: true))
                {
                    foreach (var id in section)
                        WriteGuid(values, id);
                }

                arrays.Write("RewardIds\0"u8);
                arrays.Write(14);
                arrays.Write("ArrayProperty\0"u8);
                arrays.Write(checked((int)records.Length + sizeof(int)));
                arrays.Write(15);
                arrays.Write("StructProperty\0"u8);
                arrays.Write(3);
                arrays.Write((byte)0);
                arrays.Write(section.Length + (invalidCount ? 1 : 0));
                records.Position = 0;
                records.CopyTo(payload);
            }
        }

        using var save = new BinaryWriter(File.Create(savePath));
        save.Write("GVAS"u8);
        save.Write("/Script/FairlightGameFramework.FLGlobalCampaignProgression\0"u8);
        save.Write("GrantedRewardsByMission\0"u8);
        save.Write(12);
        save.Write("MapProperty\0"u8);
        save.Write(checked((int)payload.Length));
        save.Write(5);
        save.Write("TMap\0"u8);
        save.Write(3);
        save.Write((byte)0);
        payload.Position = 0;
        payload.CopyTo(save.BaseStream);

        if (afterMap is not null)
            WriteGuid(save, afterMap);
    }

    private static void WriteGuid(BinaryWriter target, string id)
    {
        target.Write("ScriptStruct /Script/CoreUObject.Guid\0"u8);
        target.Write((byte)1);
        target.Write(16);
        target.Write(Convert.FromHexString(id));
    }
}
