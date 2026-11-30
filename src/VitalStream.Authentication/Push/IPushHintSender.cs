// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Push;

/// <summary>Sends one silent hint to one APNs device token. Tests replace it with a fake.</summary>
public interface IPushHintSender
{
    Task<PushResult> SendAsync(string deviceToken, CancellationToken cancellationToken);
}
