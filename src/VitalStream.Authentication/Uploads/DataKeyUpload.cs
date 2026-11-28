// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Uploads;

/// <summary>The batch's data key as the phone sealed it to the group key (HPKE enc, wrapped key, commitment tag).</summary>
public sealed record DataKeyUpload(byte[] HpkeEnc, byte[] WrappedDek, byte[] CommitTag)
{
    public override string ToString() => nameof(DataKeyUpload);
}
