// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using VitalStream.Crypto.Encoding;

namespace VitalStream.Crypto.Payload;

/// <summary>
/// The plaintext columns a sample ciphertext is bound to. Moving a ciphertext to a row with any different value
/// makes decryption fail.
/// </summary>
/// <param name="UserId">Owner of the sample.</param>
/// <param name="SampleUuid">The sample's UUID.</param>
/// <param name="Type">Sample type identifier.</param>
/// <param name="StartUs">Start time, microseconds since the Unix epoch, UTC.</param>
/// <param name="EndUs">End time, microseconds since the Unix epoch, UTC.</param>
/// <param name="SourceId">Source identifier.</param>
/// <param name="PayloadVersion">Version of the plaintext payload format, encoded as int64 like every integer.</param>
public sealed record SampleAad(
    Guid UserId,
    Guid SampleUuid,
    string Type,
    long StartUs,
    long EndUs,
    string SourceId,
    int PayloadVersion)
{
    /// <summary>Encodes <c>canon(suite, user_id, sample_uuid, type, start_us, end_us, source_id, payload_version)</c>.</summary>
    public byte[] ToBytes() => new CanonicalWriter()
        .Add(Vs1Suite.Name)
        .Add(UserId)
        .Add(SampleUuid)
        .Add(Type)
        .Add(StartUs)
        .Add(EndUs)
        .Add(SourceId)
        .Add((long)PayloadVersion)
        .ToArray();
}
