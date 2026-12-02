// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>
/// Sample type groups. Each has its own key pair, and read scopes are granted per group. Their names, as stored and as bound
/// into the encryption, come from the crypto suite's type group map (see <c>TypeGroupNames</c>).
/// </summary>
public enum TypeGroup
{
    Activity,
    Body,
    Vitals,
    Sleep,
    Nutrition,
    Mindfulness,
    Reproductive,
    Symptoms,
    Workouts,
    Routes,
    Location,
    Device,
    Clinical,
}
