// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Entities;

/// <summary>Sample type groups. Each has its own key pair, and read scopes are granted per group.</summary>
public enum TypeGroup
{
    Activity,
    Body,
    Vitals,
    Sleep,
    Nutrition,
    Mindfulness,
    Reproductive,
    Workouts,
    Clinical,
}
