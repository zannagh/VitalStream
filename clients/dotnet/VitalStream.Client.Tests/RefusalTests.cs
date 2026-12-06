// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text;
using VitalStream.Client.Crypto;
using VitalStream.Client.Records;

namespace VitalStream.Client.Tests;

/// <summary>What the opener refuses without failing the page. Every key and payload here is made up.</summary>
public sealed class RefusalTests
{
    private static readonly System.Text.Json.JsonElement DataKey = Vectors.Load("vs1/data-key.json");
    private static readonly Guid User = Guid.Parse(DataKey.GetProperty("context").Text("user_id"));
    private static readonly OpenedDataKey Vitals = new(Guid.NewGuid(), "vitals", DataKey.Hex("data_key"), DataKey.Hex("commit_tag"));

    [Fact]
    public void ATypeOfAnotherGroup_IsRefused_ThoughItsSealVerifies()
    {
        var record = TestSeal.Record(Vitals, User, "HKCategoryTypeIdentifierSleepAnalysis", "{}"u8.ToArray());
        var aad = Canon.Encode("VS1", "sample", User, "vitals", record.Uuid, record.Type, 0L, 500L, record.SourceId!.Value, 1L, Vitals.CommitTag);

        Assert.NotEmpty(Primitives.Open(Vitals.Key, record.Nonce, record.Ciphertext, aad));
        Assert.Null(SamplePayload.Open(Vitals, User, record));
    }

    [Fact]
    public void AnUnknownType_Opens_BoundToTheGroupOfItsSeal()
    {
        var record = TestSeal.Record(Vitals, User, "VitalStreamTypeOfTomorrow", "{\"v\":1}"u8.ToArray());

        Assert.Equal("{\"v\":1}", Encoding.UTF8.GetString(SamplePayload.Open(Vitals, User, record)!));
        Assert.Null(SamplePayload.Open(Vitals, User, record with { Group = "activity" }));
    }

    [Fact]
    public void AnotherAccount_DoesNotOpen()
    {
        var record = TestSeal.Record(Vitals, User, "HKQuantityTypeIdentifierHeartRate", "{}"u8.ToArray());

        Assert.Null(SamplePayload.Open(Vitals, Guid.NewGuid(), record));
    }

    [Fact]
    public void ADataKeyThatIsNot32Bytes_IsRefused_BeforeItsCommitTag()
    {
        var shortKey = new byte[16];
        var info = Canon.Encode("VS1", "dek", User, "vitals", 1L);
        var (enc, wrapped) = Hpke.Seal(DataKey.Hex("group_public_key"), info, shortKey);
        var sealedKey = new SealedRecordKey(Guid.NewGuid(), "vitals", 1, enc, wrapped, KeyRing.CommitTag(shortKey));

        Assert.Null(KeyRing.OpenDataKey(sealedKey, User, DataKey.Hex("group_private_key")));
    }

    [Fact]
    public void KeysOfAnotherCredential_RefuseEveryStoredRecord()
    {
        var page = ApiPagesVectorTests.Pages()[0];
        var opener = new SealedRecordOpener(ReceiverKey.Generate(), Guid.NewGuid());

        var opened = opener.Open(page.Keys, page.Records);

        Assert.All(opened, r => Assert.Equal(RecordStatus.Refused, r.Status));
    }

    [Fact]
    public void KeysOfAnotherAccount_AreRefused_GivenOrPinnedFromTheFirstPage()
    {
        var page = ApiPagesVectorTests.Pages()[0];
        var pinned = ApiPagesVectorTests.Opener();
        pinned.Open(page.Keys, page.Records);

        var given = ApiPagesVectorTests.Opener(Guid.NewGuid()).Open(page.Keys, page.Records);
        var later = pinned.Open(page.Keys with { UserId = Guid.NewGuid() }, page.Records);

        Assert.Equal(page.Keys.UserId, pinned.UserId);
        Assert.All(given.Concat(later), r => Assert.Equal(RecordStatus.Refused, r.Status));
    }

    [Fact]
    public void ABundleWhoseKeysDoNotOpen_PinsNoAccount()
    {
        var page = ApiPagesVectorTests.Pages()[0];
        var opener = ApiPagesVectorTests.Opener();

        var empty = opener.Open(page.Keys with { UserId = Guid.NewGuid(), Groups = [] }, page.Records);
        var real = opener.Open(page.Keys, page.Records);

        Assert.All(empty, r => Assert.Equal(RecordStatus.Refused, r.Status));
        Assert.All(real, r => Assert.Equal(RecordStatus.Opened, r.Status));
        Assert.Equal(page.Keys.UserId, opener.UserId);
    }

    [Fact]
    public void MissingFields_RefuseTheRecord_NotThePage()
    {
        var page = ApiPagesVectorTests.Pages()[0];
        var opener = ApiPagesVectorTests.Opener();
        var broken = page.Records[0] with { Type = null!, Change = "stored" };

        var opened = opener.Open(page.Keys, [broken, null, page.Records[0] with { Change = null! }, page.Records[1]]);
        var keyless = opener.Open(page.Keys with { Groups = null!, DataKeys = null! }, page.Records);

        Assert.Equal([RecordStatus.Refused, RecordStatus.Refused, RecordStatus.Refused, RecordStatus.Opened], opened.Select(r => r.Status));
        Assert.All(keyless, r => Assert.Equal(RecordStatus.Refused, r.Status));
    }

    [Fact]
    public void SealedKeys_DoNotNameTheAccount()
    {
        var keys = ApiPagesVectorTests.Pages()[0].Keys;

        Assert.DoesNotContain(keys.UserId.ToString(), keys.ToString(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(keys.UserId.ToString("N"), keys.ToString(), StringComparison.OrdinalIgnoreCase);
    }
}
