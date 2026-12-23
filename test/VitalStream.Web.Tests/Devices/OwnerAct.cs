// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Tests.Devices;

/// <summary>What the owner or the old phone may do against a takeover (<see cref="TakeoverScene.ActAsync"/>).</summary>
public enum OwnerAct
{
    CancelOnTheWeb,
    RemoveOnTheWeb,
    Freeze,
    CancelOnTheOldPhone,
}
