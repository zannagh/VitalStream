// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using VitalStream.Authentication.PhoneMoves;
using VitalStream.Web.Tests.Ui;

namespace VitalStream.Web.Tests.Devices;

/// <summary><c>test/vectors/vs1/move-qr.json</c>: the server writes the move QR exactly as the phone reads it.</summary>
public sealed class PhoneMoveQrVectorTests
{
    [Fact]
    public void Text_IsTheFirstAcceptedPayloadByteForByte()
    {
        var path = Path.Combine(RepositoryPaths.Root(), "test", "vectors", "vs1", "move-qr.json");
        var first = JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("accepted")[0];

        var text = PhoneMoveQr.Text(
            first.GetProperty("server").GetString()!,
            Guid.Parse(first.GetProperty("account").GetString()!),
            Guid.Parse(first.GetProperty("move").GetString()!),
            Convert.FromHexString(first.GetProperty("code").GetString()!));

        Assert.Equal(first.GetProperty("payload").GetString(), text);
        var (userId, moveId) = (Guid.NewGuid(), Guid.NewGuid());
        Assert.Throws<ArgumentException>(() => PhoneMoveQr.Text("https://a.example", userId, moveId, new byte[15]));
        string[] servers =
        [
            "http://a.example", "https://a.example/", "https://a.example/x", "https://u@a.example", "https://A.example",
            string.Empty,
        ];
        foreach (var server in servers)
        {
            Assert.Throws<ArgumentException>(() => PhoneMoveQr.Text(server, userId, moveId, new byte[16]));
        }
    }
}
