// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Client.Api;

namespace VitalStream.Client.Writes;

/// <summary>
/// Signs a client's writes when it has a signing key: the account's id comes from the client, or once from
/// <c>GET /api/v1/me</c>; each signature is dated by the client's clock. Without a key, requests go out as they are.
/// </summary>
internal sealed class WriteSigner(VitalStreamClient client, Guid credentialId, Guid? userId, VitalStreamClientOptions? options)
{
    private Guid? account = userId;

    public async Task<WriteRequest> SignAsync(WriteRequest request, CancellationToken cancellationToken)
    {
        if (options?.SigningKey is not { } key)
        {
            return request;
        }

        if (!double.IsFinite(request.Value))
        {
            throw new ArgumentOutOfRangeException(nameof(request), "Only a finite value can be written.");
        }

        var user = await AccountAsync(cancellationToken).ConfigureAwait(false);
        var at = options.Time.GetUtcNow().ToUnixTimeMilliseconds();
        return request with { SignedAtMs = at, Signature = key.Sign(WriteSignature.Create(user, credentialId, request, at)) };
    }

    public async Task<IReadOnlyDictionary<string, string>?> DeleteHeadersAsync(Guid sampleUuid, CancellationToken cancellationToken)
    {
        if (options?.SigningKey is not { } key)
        {
            return null;
        }

        var user = await AccountAsync(cancellationToken).ConfigureAwait(false);
        var at = options.Time.GetUtcNow().ToUnixTimeMilliseconds();
        var signature = key.Sign(WriteSignature.Delete(user, credentialId, WriteSignature.DeleteKey(sampleUuid), sampleUuid, at));
        return new Dictionary<string, string>
        {
            ["VitalStream-Signed-At"] = at.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["VitalStream-Signature"] = Convert.ToBase64String(signature),
        };
    }

    private async Task<Guid> AccountAsync(CancellationToken cancellationToken) =>
        account ??= (await client.GetMeAsync(cancellationToken).ConfigureAwait(false)).UserId;
}
