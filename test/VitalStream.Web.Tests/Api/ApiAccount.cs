// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Web.Tests.Devices;
using VitalStream.Web.Tests.Identity;

namespace VitalStream.Web.Tests.Api;

/// <summary>
/// An account made by phone setup whose phone holds its group keys, and what that phone has listed since: the newest
/// manifest it sent and every credential grant it lists, so each new grant goes into a manifest that keeps the earlier ones.
/// </summary>
internal sealed class ApiAccount
{
    private readonly List<byte[]> grants = [];

    private byte[] head;

    private long counter;

    public ApiAccount(MovedWithClients moved)
    {
        Moved = moved;
        head = moved.Change2.Signed;
        counter = moved.Change2.Manifest.Counter;
    }

    public MovedWithClients Moved { get; private set; }

    public Guid UserId => Moved.UserId;

    public Browser Browser => Moved.Browser;

    public SyntheticPhone Phone => Moved.Phone;

    public void Deconstruct(out Guid userId, out Browser browser, out SyntheticPhone phone) => (userId, browser, phone) = (UserId, Browser, Phone);

    /// <summary>
    /// The phone approves <paramref name="credentialId"/> to read <paramref name="groups"/>: it signs a grant, lists it with
    /// the earlier ones in its next manifest, and uploads wraps of its own group keys for the credential's receiver key. The
    /// grant runs <paramref name="days"/> days.
    /// </summary>
    public async Task GrantAsync(IdentityHost host, Guid credentialId, IReadOnlyList<string> groups, int days = 30)
    {
        var grant = CredentialGrantFlows.Grant(Moved, credentialId, host.Clock.GetUtcNow(), days: days, groups: groups);
        grants.Add(grant);
        counter++;
        head = await CredentialGrantFlows.ListAfterAsync(host, Moved, counter, head, [.. grants]);
        using var uploaded = await CredentialGrantFlows.PostAsync(Moved, CredentialGrantFlows.UploadWithKeys(Moved, credentialId, grant, groups));
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
    }

    /// <summary>
    /// The phone rotates its keys after the newest manifest it sent: every group one epoch up, with new group keys it keeps.
    /// A grant is for one key epoch, so the rotation lists none and each reader waits for the phone to grant it again.
    /// </summary>
    public async Task RotateAsync(IdentityHost host)
    {
        Moved = await CredentialGrantFlows.RotatedAsync(host, Moved, counter + 1, head);
        (head, counter) = (Moved.Change2.Signed, Moved.Change2.Manifest.Counter);
        grants.Clear();
    }
}
