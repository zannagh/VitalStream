// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Web.Sync;

/// <summary>
/// One upload's place in the <see cref="DeviceUploadGate"/>; given back once, when the request ends or the client gives
/// up on it, whichever comes first.
/// </summary>
internal sealed class DeviceUploadLease : IDisposable
{
    private readonly Action leave;

    private CancellationTokenRegistration registration;

    private int left;

    private DeviceUploadLease(Action leave) => this.leave = leave;

    public static DeviceUploadLease Start(Action leave, CancellationToken abandoned)
    {
        var lease = new DeviceUploadLease(leave);
        lease.registration = abandoned.UnsafeRegister(static state => ((DeviceUploadLease)state!).Leave(), lease);
        return lease;
    }

    public void Dispose()
    {
        registration.Dispose();
        Leave();
    }

    private void Leave()
    {
        if (Interlocked.Exchange(ref left, 1) == 0)
        {
            leave();
        }
    }
}
