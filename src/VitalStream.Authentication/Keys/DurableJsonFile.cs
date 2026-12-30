// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// Reads and writes a JSON state file outside the database (the manifest anchors, the write grants) durably: the new
/// content goes to a new temporary file with a random name and mode 0600, which is flushed to disk and renamed over the
/// old one, and then the directory itself is flushed, so the rename survives a power loss. The file keeps mode 0600.
/// </summary>
internal static class DurableJsonFile
{
    /// <summary>The file's entries; none when there is no file.</summary>
    /// <exception cref="InvalidDataException">The file exists but holds null, or an entry that is null: not what was written.</exception>
    public static Dictionary<Guid, T> Read<T>(string path)
    {
        if (!File.Exists(path))
        {
            return [];
        }

        var read = JsonSerializer.Deserialize<Dictionary<Guid, T>>(File.ReadAllBytes(path));
        return read is not null && read.Values.All(v => v is not null) ? read : throw new InvalidDataException("A state file holds no entries.");
    }

    /// <exception cref="IOException">The file or its directory could not be written or flushed.</exception>
    public static void Write<T>(string path, Dictionary<Guid, T> entries) =>
        Write(path, entries, (temporary, full) => File.Move(temporary, full, overwrite: true));

    /// <summary>Writes the file as durably, but never over an existing one.</summary>
    /// <exception cref="IOException">The file exists, also when another process made it meanwhile, or could not be written.</exception>
    public static void Create<T>(string path, Dictionary<Guid, T> entries) => Write(path, entries, MoveToNew);

    private static void Write<T>(string path, Dictionary<Guid, T> entries, Action<string, string> move)
    {
        var full = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(directory);
        var temporary = full + "." + Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8)) + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, CreateOptions()))
            {
                JsonSerializer.Serialize(stream, entries);
                stream.Flush(flushToDisk: true);
            }

            move(temporary, full);
        }
        catch
        {
            File.Delete(temporary);
            throw;
        }

        FlushDirectory(directory);
    }

    // On Unix File.Move looks for the target and then renames over it, so a file made in between would be lost; a hard link
    // is refused when the target exists. File.Move remains for Windows and for file systems without hard links.
    private static void MoveToNew(string temporary, string full)
    {
        if (!OperatingSystem.IsWindows() && link(temporary, full) == 0)
        {
            File.Delete(temporary);
            return;
        }

        File.Move(temporary, full, overwrite: false);
    }

    // A new file nobody else may have opened (CreateNew, unique name), readable and writable by the service user only.
    private static FileStreamOptions CreateOptions()
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows())
        {
            options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        return options;
    }

    // .NET cannot open a directory as a stream; on Linux and macOS the C library does it (O_RDONLY is 0 on both).
    private static void FlushDirectory(string directory)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            return;
        }

        var handle = open(directory, 0);
        if (handle < 0)
        {
            throw new IOException("A state file's directory could not be opened to flush it.");
        }

        try
        {
            if (fsync(handle) != 0)
            {
                throw new IOException("A state file's directory could not be flushed.");
            }
        }
        finally
        {
            _ = close(handle);
        }
    }

#pragma warning disable SA1300, IDE1006 // The C library's names.
    [DllImport("libc", SetLastError = true)]
    private static extern int open([MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    [DllImport("libc", SetLastError = true)]
    private static extern int link([MarshalAs(UnmanagedType.LPUTF8Str)] string existing, [MarshalAs(UnmanagedType.LPUTF8Str)] string created);

    [DllImport("libc", SetLastError = true)]
    private static extern int fsync(int handle);

    [DllImport("libc", SetLastError = true)]
    private static extern int close(int handle);
#pragma warning restore SA1300, IDE1006
}
