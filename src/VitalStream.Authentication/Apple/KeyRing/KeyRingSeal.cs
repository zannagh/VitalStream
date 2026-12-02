// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;

namespace VitalStream.Authentication.Apple.KeyRing;

/// <summary>
/// An HMAC over a whole key element (its id and its creation, activation and expiration dates and descriptor, so the algorithm names and the wrapped secret too),
/// bound to the key ring's label. Wrapping the secret alone does not protect the rest of the file: without this seal,
/// someone who can write the directory could move a wrapped secret to another key id or stretch an expiry.
/// </summary>
internal static class KeyRingSeal
{
    internal const string AttributeName = "vsSeal";

    internal static string Compute(AppleKeyRingKey key, string label, XElement keyElement)
    {
        var macKey = HKDF.DeriveKey(HashAlgorithmName.SHA256, key.Value, 32, info: Encoding.ASCII.GetBytes("VitalStream.KeyRing.Seal.v2"));
        try
        {
            var text = new StringBuilder(label).Append('\n');
            Canonical(keyElement, text);
            return Convert.ToBase64String(HMACSHA256.HashData(macKey, Encoding.UTF8.GetBytes(text.ToString())));
        }
        finally
        {
            CryptographicOperations.ZeroMemory(macKey);
        }
    }

    internal static bool Verify(AppleKeyRingKey key, string label, XElement keyElement)
    {
        var claimed = (string?)keyElement.Attribute(AttributeName);
        if (claimed is null)
        {
            return false;
        }

        var expected = Encoding.ASCII.GetBytes(Compute(key, label, keyElement));
        return CryptographicOperations.FixedTimeEquals(expected, Encoding.ASCII.GetBytes(claimed));
    }

    private static void Canonical(XElement? element, StringBuilder text)
    {
        if (element is null)
        {
            text.Append("(none)");
            return;
        }

        text.Append('<').Append(element.Name.ToString());
        foreach (var attribute in element.Attributes().Where(a => !a.IsNamespaceDeclaration && a.Name != AttributeName).OrderBy(a => a.Name.ToString(), StringComparer.Ordinal))
        {
            text.Append(' ').Append(attribute.Name.ToString()).Append("=\"").Append(attribute.Value).Append('"');
        }

        text.Append('>');
        foreach (var node in element.Nodes())
        {
            if (node is XElement child)
            {
                Canonical(child, text);
            }
            else if (node is XText value && !string.IsNullOrWhiteSpace(value.Value))
            {
                text.Append(value.Value.Trim());
            }
        }

        text.Append("</>");
    }
}
