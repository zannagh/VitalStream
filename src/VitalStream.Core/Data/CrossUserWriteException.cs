// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Core.Data;

/// <summary>A save tried to add, change or delete a row that the current user does not own.</summary>
public sealed class CrossUserWriteException : InvalidOperationException
{
    public CrossUserWriteException(string entityName)
        : base($"Refused to save a {entityName} row that the current user does not own.")
    {
    }
}
