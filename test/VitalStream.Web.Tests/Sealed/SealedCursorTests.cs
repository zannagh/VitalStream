// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.ApiReads;
using VitalStream.Authentication.Keys;

namespace VitalStream.Web.Tests.Sealed;

/// <summary>Cursors of browser grants and API credentials never open for each other, and a credential's stay as before.</summary>
public sealed class SealedCursorTests
{
    [Fact]
    public void Cursors_AreBoundToTheKindOfReader()
    {
        using var instance = InstanceKeys.Load(TestKeyFile.Path);
        var cursors = new ApiCursors(instance);
        var id = Guid.NewGuid();
        var credential = SealedReader.Credential(id, Guid.NewGuid(), 1);
        var grant = SealedReader.BrowserGrant(id, credential.UserId, 1);
        var range = new SampleRange("HKQuantityTypeIdentifierStepCount", 0, 100);

        var forGrant = cursors.SealChanges(grant, 7, 9);
        Assert.True(cursors.TryOpenChanges(grant, forGrant, out var after, out _));
        Assert.Equal(7, after);
        Assert.False(cursors.TryOpenChanges(credential, forGrant, out _, out _));
        Assert.False(cursors.TryOpenChanges(id, forGrant, out _, out _));
        Assert.False(cursors.TryOpenSamples(credential, range, cursors.SealSamples(grant, range, 1, 2), out _, out _));

        // A credential's cursor opens both by its id and as a reader, so cursors handed out before stay valid.
        Assert.True(cursors.TryOpenChanges(credential, cursors.SealChanges(id, 3, 4), out _, out _));
        Assert.False(cursors.TryOpenChanges(grant, cursors.SealChanges(id, 3, 4), out _, out _));
    }
}
