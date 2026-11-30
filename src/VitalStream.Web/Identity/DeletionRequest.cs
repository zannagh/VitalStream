// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Identity;

/// <summary>Asks for the account's deletion; <see cref="Confirm"/> must be the word <c>delete</c>.</summary>
public sealed record DeletionRequest(string? Confirm);
