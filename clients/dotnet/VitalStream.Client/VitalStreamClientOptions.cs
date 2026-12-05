// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Client;

/// <summary>How the clients retry a 429. Nothing else is retried; a 401 never is.</summary>
public sealed class VitalStreamClientOptions
{
    /// <summary>Gets or sets how often a 429 is retried before it is thrown.</summary>
    public int MaxRetries { get; set; } = 4;

    /// <summary>Gets or sets the first wait when the answer names none; it doubles each time.</summary>
    public TimeSpan FirstRetryDelay { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>Gets or sets the longest wait.</summary>
    public TimeSpan MaxRetryDelay { get; set; } = TimeSpan.FromMinutes(1);
}
