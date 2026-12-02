// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// Decides whether a key file's permissions expose it to users other than the service. Group read is fine when the
/// file's group is one the process itself belongs to (a mounted secret with the pod's fsGroup is 0440 and owned by that
/// group); anything else the group or others can do is not.
/// </summary>
public static class KeyFileAccess
{
    private const UnixFileMode GroupRead = UnixFileMode.GroupRead;

    private const UnixFileMode Exposed =
        UnixFileMode.GroupWrite | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    private const int AtFdCwd = -100;
    private const uint StatxGid = 0x10;
    private const int StatxGidOffset = 24;

    /// <summary>True when the file is open to others than the service user, as far as can be told.</summary>
    [UnsupportedOSPlatform("windows")]
    public static bool IsShared(string file) => IsShared(File.GetUnixFileMode(file), () => FileGroup(file), ProcessGroups);

    /// <summary>The decision itself. The group and the process's groups are only looked up when group read is set.</summary>
    /// <param name="mode">The file's permissions.</param>
    /// <param name="fileGroup">The file's group, or null when it cannot be read (then group read counts as shared).</param>
    /// <param name="processGroups">The effective and supplementary groups of the process.</param>
    public static bool IsShared(UnixFileMode mode, Func<uint?> fileGroup, Func<IReadOnlySet<uint>> processGroups)
    {
        if ((mode & Exposed) != 0)
        {
            return true;
        }

        if ((mode & GroupRead) == 0)
        {
            return false;
        }

        return fileGroup() is not { } group || !processGroups().Contains(group);
    }

    private static uint? FileGroup(string file)
    {
        if (!OperatingSystem.IsLinux())
        {
            return null;
        }

        try
        {
            var buffer = new byte[256];

            // stx_mask (offset 0) says which fields the kernel filled in; the group counts only when its bit is there.
            var filled = Statx(AtFdCwd, file, 0, StatxGid, buffer) == 0 && (BitConverter.ToUInt32(buffer, 0) & StatxGid) != 0;
            return filled ? BitConverter.ToUInt32(buffer, StatxGidOffset) : null;
        }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }

    private static IReadOnlySet<uint> ProcessGroups()
    {
        var groups = new HashSet<uint> { GetEgid() };
        var count = GetGroups(0, null);
        if (count > 0)
        {
            var list = new uint[count];
            count = GetGroups(count, list);
            groups.UnionWith(list.Take(Math.Max(count, 0)));
        }

        return groups;
    }

    [DllImport("libc", EntryPoint = "statx", SetLastError = true)]
    private static extern int Statx(int dirfd, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags, uint mask, byte[] buffer);

    [DllImport("libc", EntryPoint = "getegid")]
    private static extern uint GetEgid();

    [DllImport("libc", EntryPoint = "getgroups", SetLastError = true)]
    private static extern int GetGroups(int size, uint[]? list);
}
