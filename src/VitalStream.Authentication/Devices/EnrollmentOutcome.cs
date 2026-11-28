// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Devices;

public enum EnrollmentOutcome
{
    Enrolled,

    /// <summary>The code is unknown, expired or used by another phone. One answer for all, so nothing can be told apart.</summary>
    Refused,

    /// <summary>The account already has <see cref="DevicePolicy.MaxDevices"/> devices.</summary>
    TooManyDevices,
}
