// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Devices;

public sealed record EnrollmentResult(EnrollmentOutcome Outcome, Guid DeviceId = default, DateTimeOffset ExpiresAt = default)
{
    public static readonly EnrollmentResult Refused = new(EnrollmentOutcome.Refused);
}
