// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Collections.ObjectModel;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection.AuthenticatedEncryption.ConfigurationModel;
using Microsoft.AspNetCore.DataProtection.Repositories;
using Microsoft.Extensions.Logging;

namespace VitalStream.Authentication.Apple.KeyRing;

/// <summary>
/// Hands data protection only the keys <see cref="AppleKeyRingEncryptor"/> wrapped. Data protection would otherwise
/// take a plaintext key file as it is (or one naming another decryptor), so whoever can write to the directory, without
/// the pepper, could plant a key they know. The check allows exactly the shape this key ring writes; any other key is
/// left out, and so cannot seal or open anything.
/// </summary>
public sealed partial class AppleKeyRingRepository(
    IXmlRepository inner,
    ILogger logger,
    AppleKeyRingKey key,
    string label,
    bool acceptUnsealed = false) : IXmlRepository
{
    private static readonly XNamespace Schema = "http://schemas.asp.net/2015/03/dataProtection";

    public IReadOnlyCollection<XElement> GetAllElements()
    {
        var accepted = new List<XElement>();
        foreach (var element in inner.GetAllElements())
        {
            if (element.Name != "key" || (IsWrapped(element) && IsSealed(element)))
            {
                accepted.Add(element);
                continue;
            }

            // Only a parsed id is logged: the file's content is not trusted, and may hold key material.
            var id = Guid.TryParse((string?)element.Attribute("id"), out var parsed) ? parsed.ToString() : "(unreadable)";
            LogRefused(logger, id);
        }

        return new ReadOnlyCollection<XElement>(accepted);
    }

    public void StoreElement(XElement element, string friendlyName)
    {
        if (element.Name == "key")
        {
            element = new XElement(element);
            element.SetAttributeValue(KeyRingSeal.AttributeName, KeyRingSeal.Compute(key, label, element));
        }

        inner.StoreElement(element, friendlyName);
    }

    /// <summary>
    /// A key must carry a seal that matches its id, dates and descriptor under this ring's key and label. Only the Apple
    /// key ring, which wrote keys without a seal before it existed, may still read those (acceptUnsealed).
    /// </summary>
    private bool IsSealed(XElement element) =>
        element.Attribute(KeyRingSeal.AttributeName) is null ? acceptUnsealed : KeyRingSeal.Verify(key, label, element);

    private static bool IsWrapped(XElement key)
    {
        if (Only(key.Elements("descriptor")) is not { } outer ||
            !Names(outer.Attribute("deserializerType"), typeof(AuthenticatedEncryptorDescriptorDeserializer)) ||
            Only(outer.Elements()) is not { } descriptor || descriptor.Name != "descriptor")
        {
            return false;
        }

        // Besides the algorithm names, the descriptor may hold one thing: the secret, wrapped by this key ring.
        var others = descriptor.Elements().Where(child => child.Name != "encryption" && child.Name != "validation");
        return descriptor.Elements("encryption").Concat(descriptor.Elements("validation")).All(algorithm => !algorithm.HasElements) &&
               Only(others) is { } secret && secret.Name == Schema + "encryptedSecret" &&
               Names(secret.Attribute("decryptorType"), typeof(AppleKeyRingDecryptor)) &&
               Only(secret.Elements()) is { } wrapped && wrapped.Name == AppleKeyRingEncryptor.ElementName &&
               !wrapped.HasElements;
    }

    private static XElement? Only(IEnumerable<XElement> elements)
    {
        var first = elements.Take(2).ToList();
        return first.Count == 1 ? first[0] : null;
    }

    /// <summary>True if an assembly-qualified type name is <paramref name="type"/>'s, in any version of its assembly.</summary>
    private static bool Names(XAttribute? attribute, Type type)
    {
        var parts = attribute?.Value.Split(',', StringSplitOptions.TrimEntries);
        return parts is { Length: >= 2 } && parts[0] == type.FullName && parts[1] == type.Assembly.GetName().Name;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Ignored Apple key ring key {KeyId}: it is not encrypted by this key ring.")]
    private static partial void LogRefused(ILogger logger, string keyId);
}
