// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Runtime.InteropServices;
using Microsoft.Extensions.Options;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// Process settings for key material. Core dumps are switched off (core size limit 0) and, on Linux, the process is
/// marked not dumpable, which also stops other processes of the same user from attaching to it or reading its memory
/// through <c>/proc</c>. Keys live in libsodium memory,
/// which is locked against swapping when the process may lock memory; libsodium does not report a failure, so this
/// checks once at start that a lock of <see cref="ProbeBytes"/> succeeds, and refuses to start otherwise unless
/// <see cref="InstanceKeyOptions.AllowUnlockedMemory"/> is set. The managed heap (passphrase strings, request bodies)
/// is not covered; that residual is documented.
/// </summary>
public static class MemoryGuard
{
    /// <summary>
    /// An unlocked session holds 11 keys, each locking at least one page: about 44 KiB with 4 KiB pages, 176 KiB with
    /// 16 KiB pages. 4 MiB covers about 90 or 23 sessions; libsodium does not report a lock that fails beyond the limit,
    /// so run with an unlimited memlock limit (<c>--ulimit memlock=-1</c>) where possible.
    /// </summary>
    public const int ProbeBytes = 4 * 1024 * 1024;

    private const int CoreLimit = 4;

    private const int SetDumpable = 4;

    /// <summary>Switches core dumps off and checks memory locking.</summary>
    /// <exception cref="OptionsValidationException">Memory cannot be locked and that was not allowed.</exception>
    public static void Apply(bool allowUnlockedMemory)
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            _ = setrlimit(CoreLimit, [0, 0]);
        }

        if (OperatingSystem.IsLinux())
        {
            _ = prctl(SetDumpable, 0, 0, 0, 0);
        }

        if (!allowUnlockedMemory && !CanLockMemory())
        {
            throw new OptionsValidationException(
                nameof(InstanceKeyOptions),
                typeof(InstanceKeyOptions),
                ["Memory cannot be locked: raise the memlock limit (for example docker run --ulimit memlock=-1) or set VitalStream:Keys:AllowUnlockedMemory=true."]);
        }
    }

    public static bool CanLockMemory()
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            return false;
        }

        var size = (nuint)ProbeBytes;
        var memory = Marshal.AllocHGlobal(ProbeBytes);
        try
        {
            if (mlock(memory, size) != 0)
            {
                return false;
            }

            _ = munlock(memory, size);
            return true;
        }
        finally
        {
            Marshal.FreeHGlobal(memory);
        }
    }

#pragma warning disable SA1300, IDE1006 // The C library's names.
    [DllImport("libc", SetLastError = true)]
    private static extern int mlock(nint address, nuint length);

    [DllImport("libc", SetLastError = true)]
    private static extern int munlock(nint address, nuint length);

    [DllImport("libc", SetLastError = true)]
    private static extern int setrlimit(int resource, [In] ulong[] limits);

    [DllImport("libc", SetLastError = true)]
    private static extern int prctl(int option, nuint arg2, nuint arg3, nuint arg4, nuint arg5);
#pragma warning restore SA1300, IDE1006
}
