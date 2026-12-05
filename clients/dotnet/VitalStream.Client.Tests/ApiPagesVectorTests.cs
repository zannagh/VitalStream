// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using VitalStream.Client.Records;

namespace VitalStream.Client.Tests;

public sealed class ApiPagesVectorTests
{
    private static readonly JsonElement Vector = Vectors.Load("vs1/api-pages.json");

    [Fact]
    public void BothPages_OpenToTheVectorsPayloads_InOrder()
    {
        var opener = new SealedRecordOpener(ReceiverKey.Parse(Vector.Text("privateKey")));

        var opened = Pages().SelectMany(page => opener.Open(page.Keys, page.Records)).ToList();

        Assert.All(opened, record => Assert.Equal(RecordStatus.Opened, record.Status));
        Assert.Equal(
            Vector.GetProperty("payloads").EnumerateArray().Select(p => p.GetString()),
            opened.Select(record => Encoding.UTF8.GetString(record.Payload!)));
    }

    [Fact]
    public void AnotherPrivateKey_OpensNothing()
    {
        var opener = new SealedRecordOpener(ReceiverKey.Generate());
        var page = Pages()[0];

        Assert.ThrowsAny<CryptographicException>(() => opener.Open(page.Keys, page.Records));
    }

    [Fact]
    public void AChangedRecordField_IsRefused_AndTheOthersStillOpen()
    {
        var opener = new SealedRecordOpener(ReceiverKey.Parse(Vector.Text("privateKey")));
        var page = Pages()[0];
        var records = page.Records.ToList();
        records[0] = records[0] with { EndUs = records[0].EndUs + 1 };

        var opened = opener.Open(page.Keys, records);

        Assert.Equal(RecordStatus.Refused, opened[0].Status);
        Assert.Null(opened[0].Payload);
        Assert.Equal(RecordStatus.Opened, opened[1].Status);
    }

    [Fact]
    public void ARecordClaimingAnotherGroup_IsRefused()
    {
        var opener = new SealedRecordOpener(ReceiverKey.Parse(Vector.Text("privateKey")));
        var page = Pages()[0];

        var opened = opener.Open(page.Keys, [page.Records[0] with { Group = "vitals" }]);

        Assert.Equal(RecordStatus.Refused, opened[0].Status);
    }

    [Fact]
    public void DeletedAndCiphertextlessRecords_ComeBackWithoutPayload()
    {
        var opener = new SealedRecordOpener(ReceiverKey.Parse(Vector.Text("privateKey")));
        var page = Pages()[0];

        var opened = opener.Open(page.Keys, [page.Records[0] with { Change = "deleted" }, page.Records[1] with { Ciphertext = null }]);

        Assert.Equal([RecordStatus.Deleted, RecordStatus.Unavailable], opened.Select(r => r.Status));
        Assert.All(opened, r => Assert.Null(r.Payload));
    }

    private static List<Page> Pages() =>
        [.. Vector.GetProperty("pages").EnumerateArray().Select(p => JsonSerializer.Deserialize<Page>(p.GetString()!, Vectors.Web)!)];

    private sealed record Page(SealedKeys Keys, IReadOnlyList<SealedRecord> Records, string? NextCursor);
}
