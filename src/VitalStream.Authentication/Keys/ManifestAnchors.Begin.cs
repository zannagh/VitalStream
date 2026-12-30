// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;

namespace VitalStream.Authentication.Keys;

/// <summary>
/// The anchor file of an instance without accounts. It is written once the start's check found the instance fresh, so
/// that from then on a missing file means a lost one. It holds one empty entry under an id no account has, since a file
/// without any entry counts as a blanked one.
/// </summary>
public sealed partial class ManifestAnchors
{
    private static readonly Guid BegunKey = Guid.Empty;

    /// <summary>
    /// Whether the file holds anything about an account, a deleted one included. One that does not proves nothing about
    /// a database that has accounts: it may come from another instance's volume.
    /// </summary>
    public bool HoldsAccounts()
    {
        lock (gate)
        {
            try
            {
                return Load().Keys.Any(key => key != BegunKey);
            }
            catch (Exception exception) when (exception is InvalidDataException or JsonException)
            {
                return false;
            }
        }
    }

    /// <summary>
    /// Writes the anchor file of a fresh instance. A file that is there by now (another host on the volume was faster)
    /// is kept, and read again.
    /// </summary>
    /// <exception cref="IOException">The file could not be written.</exception>
    public void Begin()
    {
        lock (gate)
        {
            var begun = new Dictionary<Guid, AnchorEntry> { [BegunKey] = new AnchorEntry() };
            try
            {
                DurableJsonFile.Create(options.Value.AnchorFile, begun);
                entries = begun;
            }
            catch (IOException) when (FileExists())
            {
                entries = null;
            }
        }
    }
}
