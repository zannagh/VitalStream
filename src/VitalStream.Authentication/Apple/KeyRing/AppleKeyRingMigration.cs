// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Xml.Linq;
using Microsoft.Extensions.Logging;

namespace VitalStream.Authentication.Apple.KeyRing;

/// <summary>
/// Seals once the Apple key ring keys written before <see cref="KeyRingSeal"/> existed. A legacy key is sealed only if
/// it has the shape this ring wrote and its wrapped secret opens under this instance's key, so a planted or foreign key
/// stays unsealed (and is then ignored by <see cref="AppleKeyRingRepository"/>). The file is replaced atomically.
/// </summary>
internal static partial class AppleKeyRingMigration
{
    internal static void SealLegacyKeys(string directory, AppleKeyRingKey key, ILogger logger)
    {
        if (!Directory.Exists(directory))
        {
            return;
        }

        foreach (var file in Directory.GetFiles(directory, "*.xml"))
        {
            try
            {
                Seal(file, key, logger);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Xml.XmlException)
            {
                LogSkipped(logger, Path.GetFileName(file));
            }
        }
    }

    private static void Seal(string file, AppleKeyRingKey key, ILogger logger)
    {
        var element = XElement.Load(file);
        if (element.Name != "key" || element.Attribute(KeyRingSeal.AttributeName) is not null ||
            !AppleKeyRingRepository.IsWrapped(element) || !Opens(element, key))
        {
            return;
        }

        element.SetAttributeValue(KeyRingSeal.AttributeName, KeyRingSeal.Compute(key, AppleKeyRingKey.Label, element));
        var temp = Path.Combine(Path.GetDirectoryName(file)!, ".seal-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            element.Save(temp);
            File.Move(temp, file, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }

        LogSealed(logger, Path.GetFileName(file));
    }

    private static bool Opens(XElement keyElement, AppleKeyRingKey key)
    {
        var wrapped = keyElement.Element("descriptor")?.Element("descriptor")?.Elements().FirstOrDefault(e => e.Name.LocalName == "encryptedSecret")?.Elements().FirstOrDefault();
        if (wrapped is null)
        {
            return false;
        }

        try
        {
            _ = AppleKeyRingDecryptor.Open(key, wrapped);
            return true;
        }
        catch (Exception e) when (e is CryptographicException or FormatException)
        {
            return false;
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Sealed legacy Apple key ring file {File}.")]
    private static partial void LogSealed(ILogger logger, string file);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not read Apple key ring file {File} to seal it.")]
    private static partial void LogSkipped(ILogger logger, string file);
}
