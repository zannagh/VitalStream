// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.PhoneMoves;

/// <summary>
/// The test read's answer: every listed group and epoch that holds stored data (names ascending by their bytes, epochs
/// ascending), and the newest stored record of each. No cap: the phone must open one record of every epoch listed.
/// </summary>
public sealed record PhoneMoveTestAnswer(IReadOnlyList<PhoneMoveTestEpoch> Epochs, IReadOnlyList<PhoneMoveTestRecord> Records)
{
    public override string ToString() => nameof(PhoneMoveTestAnswer);
}
