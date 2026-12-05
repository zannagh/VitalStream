// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Globalization;
using VitalStream.Client.Crypto;
using VitalStream.Client.Records;

namespace VitalStream.Client.Tests;

public sealed class DataKeyVectorTests
{
    private static readonly System.Text.Json.JsonElement Vector = Vectors.Load("vs1/data-key.json");

    [Fact]
    public void TheWrappedKey_OpensWithTheGroupKey_AndCarriesTheCommitTag()
    {
        var context = Vector.GetProperty("context");
        var sealedKey = new SealedRecordKey(
            Guid.NewGuid(),
            context.Text("group"),
            int.Parse(context.Text("group_epoch"), CultureInfo.InvariantCulture),
            Vector.Hex("enc"),
            Vector.Hex("wrapped_key"),
            Vector.Hex("commit_tag"));

        var opened = KeyRing.OpenDataKey(sealedKey, Guid.Parse(context.Text("user_id")), Vector.Hex("group_private_key"));

        Assert.NotNull(opened);
        Assert.Equal(Vector.Hex("data_key"), opened.Key);
        Assert.Equal(Vector.Hex("commit_tag"), KeyRing.CommitTag(opened.Key));
    }

    [Fact]
    public void AWrongCommitTag_RefusesTheKey()
    {
        var context = Vector.GetProperty("context");
        var tag = Vector.Hex("commit_tag");
        tag[0] ^= 1;
        var sealedKey = new SealedRecordKey(Guid.NewGuid(), context.Text("group"), 1, Vector.Hex("enc"), Vector.Hex("wrapped_key"), tag);

        Assert.Null(KeyRing.OpenDataKey(sealedKey, Guid.Parse(context.Text("user_id")), Vector.Hex("group_private_key")));
    }

    [Fact]
    public void SealingWithTheVectorsEphemeralKey_GivesTheWrappedKey()
    {
        var (enc, wrapped) = Hpke.Seal(Vector.Hex("group_public_key"), Vector.Hex("info"), Vector.Hex("data_key"), null, Vector.Hex("ephemeral_private_key"));

        Assert.Equal(Vector.Hex("enc"), enc);
        Assert.Equal(Vector.Hex("wrapped_key"), wrapped);
    }
}
