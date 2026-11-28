// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

namespace VitalStream.Authentication.Accounts;

/// <summary>The file that hands the setup token to the operator: readable by the service user only.</summary>
public static class SetupTokenFile
{
    public static void Write(string path, string token)
    {
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        // Deleted first: the mode below applies only to a file that is created.
        File.Delete(path);
        var stream = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows())
        {
            stream.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        }

        using var writer = new StreamWriter(path, stream);
        writer.WriteLine(token);
    }

    /// <summary>Removes the file once the token is used up or the instance is claimed. A missing file is fine.</summary>
    public static void Delete(string path) => File.Delete(path);
}
