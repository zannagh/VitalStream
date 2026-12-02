// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sync;

/// <summary>One upload's place in the <see cref="DeviceUploadGate"/>; given back once, however often it is disposed.</summary>
internal sealed class DeviceUploadLease(Action leave) : IDisposable
{
    private int disposed;

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) == 0)
        {
            leave();
        }
    }
}
