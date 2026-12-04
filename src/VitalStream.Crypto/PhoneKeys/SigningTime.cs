// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Crypto.PhoneKeys;

/// <summary>
/// The time of a new manifest. The server's time can only cause a question: it never blocks signing and never sets the date.
/// </summary>
public sealed record SigningTime(SigningTimeResult Result, long? AtMs, IReadOnlyList<SigningTimeReason> Reasons)
{
    private const long MinuteMs = 60_000;

    private const long DayMs = 24 * 60 * MinuteMs;

    public static SigningTime Decide(long nowMs, long? serverMs, long? lastMs)
    {
        if (nowMs < 1)
        {
            return new SigningTime(SigningTimeResult.Unusable, null, []);
        }

        // All three times are at least 1 where they are subtracted, so nothing overflows.
        if (lastMs - nowMs > DayMs)
        {
            return new SigningTime(SigningTimeResult.Repair, null, []);
        }

        var reasons = new List<SigningTimeReason>();
        if (lastMs is null)
        {
            reasons.Add(SigningTimeReason.NoLast);
        }
        else if (nowMs - lastMs > 30 * DayMs)
        {
            reasons.Add(SigningTimeReason.LongAgo);
        }

        if (serverMs is null or < 1)
        {
            reasons.Add(SigningTimeReason.ServerMissing);
        }
        else if (Math.Abs(nowMs - serverMs.Value) > 10 * MinuteMs)
        {
            reasons.Add(SigningTimeReason.ServerDiffers);
        }

        return new SigningTime(reasons.Count == 0 ? SigningTimeResult.Sign : SigningTimeResult.Ask, Math.Max(nowMs, lastMs ?? 0), reasons);
    }
}
