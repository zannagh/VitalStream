// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Net;
using VitalStream.Authentication.Context;
using VitalStream.Crypto.Manifest;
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

    // The context groups the phone listed last, with their private keys: listed again when it turns context data back on.
    private List<(ManifestGroupKey Listed, byte[] Key)>? context;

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
        await ApproveAsync(host, grant, CredentialGrantFlows.UploadWithKeys(Moved, credentialId, grant, groups));
    }

    /// <summary>
    /// The phone approves the write client <paramref name="credentialId"/> to write <paramref name="groups"/>: a grant of
    /// access <c>write</c> to the client's signing key, listed with the earlier ones, uploaded without wraps.
    /// </summary>
    public async Task GrantWriterAsync(IdentityHost host, Guid credentialId, IReadOnlyList<string> groups, byte[] signingKey)
    {
        var grant = CredentialGrantFlows.Grant(Moved, credentialId, host.Clock.GetUtcNow(), signingKey, access: "write", groups: groups);
        await ApproveAsync(host, grant, new { credentialId, grant, wraps = Array.Empty<object>() });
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

    /// <summary>
    /// The phone turns context data on or off in its next manifest (a change 0, with the earlier grants). On lists the
    /// location and device groups beside the health groups. Off leaves the device group out: the server's switch is on only
    /// while every context group is listed, and a grant stays in force only while the manifest lists each group it names,
    /// so this is the one off state in which grants of location (a hook's must name all its groups) still hold. Turned on
    /// again, the same keys are listed.
    /// </summary>
    public async Task SetContextAsync(IdentityHost host, bool on)
    {
        var change = Moved.Change2;
        var keys = change.GroupKeys!;
        var listed = change.Manifest.Groups.Where(g => ContextData.IsContextGroup(g.Group)).Select(g => (g, keys[g.Group])).ToList();
        context = listed.Count == ContextData.Groups.Count ? listed : context ?? [.. ContextData.Groups.Select(NewContextGroup)];
        var kept = context.Where(c => on || c.Listed.Group == "location").ToList();
        var groups = change.Manifest.Groups.Where(g => !ContextData.IsContextGroup(g.Group)).Concat(kept.Select(c => c.Listed));
        var held = keys.Where(k => !ContextData.IsContextGroup(k.Key)).Concat(kept.Select(c => KeyValuePair.Create(c.Listed.Group, c.Key)));
        await SendSealsAsync(change.Manifest.Groups, kept.Select(c => c.Listed));
        var manifest = change.Manifest with { Groups = [.. groups.OrderBy(g => g.Group, StringComparer.Ordinal)] };
        Moved = Moved with { Change2 = change with { Manifest = manifest, GroupKeys = held.ToDictionary() } };
        counter++;
        head = await CredentialGrantFlows.ListAfterAsync(host, Moved, counter, head, [.. grants]);
    }

    /// <summary>The phone turns context data on with new keys: the location and device seals, then a change 0 that lists both groups.</summary>
    public async Task TurnOnContextAsync(IdentityHost host)
    {
        Moved = await ContextGroupFlows.TurnOnAsync(host, Moved, counter + 1, head, [.. grants]);
        (head, counter) = (Moved.Change2.Signed, Moved.Change2.Manifest.Counter);
    }

    private static (ManifestGroupKey Listed, byte[] Key) NewContextGroup(string group)
    {
        var key = PhoneKeyFlows.NewX25519Private();
        return (new ManifestGroupKey(group, 1, PhoneKeyFlows.PublicOf(key)), key);
    }

    // The seals of the context groups the next manifest lists and the newest did not, sent first as the phone does: the
    // intake takes no newly listed group without its seal.
    private async Task SendSealsAsync(IReadOnlyList<ManifestGroupKey> before, IEnumerable<ManifestGroupKey> next)
    {
        var added = next.Where(g => !before.Any(b => b.Group == g.Group && b.GroupEpoch == g.GroupEpoch && b.PublicKey.SequenceEqual(g.PublicKey)))
            .Select(g => PhoneKeyFlows.Seal(g.Group, g.GroupEpoch, g.PublicKey))
            .ToList();
        if (added.Count == 0)
        {
            return;
        }

        using var sent = await Moved.Phone.SendAsync(HttpMethod.Post, ContextGroupFlows.SealsPath, body: new { seals = added });
        Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
    }

    // Lists the grant with the earlier ones in the phone's next manifest, then uploads it.
    private async Task ApproveAsync(IdentityHost host, byte[] grant, object upload)
    {
        grants.Add(grant);
        counter++;
        head = await CredentialGrantFlows.ListAfterAsync(host, Moved, counter, head, [.. grants]);
        using var uploaded = await CredentialGrantFlows.PostAsync(Moved, upload);
        Assert.Equal(HttpStatusCode.OK, uploaded.StatusCode);
    }
}
