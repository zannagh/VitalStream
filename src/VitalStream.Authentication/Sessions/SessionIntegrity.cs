// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Authentication.Keys;
using VitalStream.Core.Entities;
using VitalStream.Crypto;
using VitalStream.Crypto.Encoding;
using VitalStream.Crypto.Wraps;

namespace VitalStream.Authentication.Sessions;

/// <summary>
/// Tags and checks every column a session lookup trusts, <c>canon("VS1", "session-row", id, user_id, id_hash,
/// created_at_ms, expires_at_ms)</c>, under the pepper-derived row key. The keyed id hash alone says only that someone
/// holds the cookie; the tag also binds whose session it is and how old: a valid session row of one's own moved to
/// another account, or made younger, fails it. The last-seen time is bookkeeping for the idle timeout and stays outside.
/// </summary>
public sealed class SessionIntegrity(InstanceKeys instance)
{
    public byte[] Tag(Session session) => CredentialRowMac.Compute(instance.Pepper, Fields(session));

    public bool Verify(Session session) => session.RowMac is { } mac && CredentialRowMac.Matches(instance.Pepper, Fields(session), mac);

    public override string ToString() => nameof(SessionIntegrity);

    private static byte[] Fields(Session session)
    {
        ArgumentNullException.ThrowIfNull(session);

        // A session that records how it signed in covers that too, so a database writer cannot turn an Apple sign-in into
        // a passkey one; sessions from before keep their tag (and count as no passkey sign-in).
        var writer = new CanonicalWriter()
            .Add(Vs1Suite.Name)
            .Add(session.Method == SignInMethod.Unknown ? "session-row" : "session-row-2")
            .Add(session.Id)
            .Add(session.UserId)
            .Add(session.IdHash)
            .Add(session.CreatedAt.ToUnixTimeMilliseconds())
            .Add(session.ExpiresAt.ToUnixTimeMilliseconds());
        if (session.Method != SignInMethod.Unknown)
        {
            writer.Add((long)session.Method).Add(session.PasskeyId ?? Guid.Empty);
        }

        return writer.ToArray();
    }
}
