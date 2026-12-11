// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System.Text.Json;
using VitalStream.Authentication.PhoneSetup;
using VitalStream.Web.Tests.Ui;

namespace VitalStream.Web.Tests.Devices;

/// <summary><c>test/vectors/vs1/setup-qr.json</c>: the server writes the setup QR exactly as the phone reads it.</summary>
public sealed class SetupQrVectorTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void Text_IsTheAcceptedPayloadByteForByte(int index)
    {
        var path = Path.Combine(RepositoryPaths.Root(), "test", "vectors", "vs1", "setup-qr.json");
        var entry = JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("accepted")[index];

        var text = SetupQr.Text(
            entry.GetProperty("server").GetString()!,
            Guid.Parse(entry.GetProperty("account").GetString()!),
            Convert.FromHexString(entry.GetProperty("code").GetString()!),
            Convert.FromHexString(entry.GetProperty("qsk").GetString()!));

        Assert.Equal(entry.GetProperty("payload").GetString(), text);
    }

    /// <summary><c>test/vectors/vs1/recovery-qr.json</c>: the recovery QR, the same shape with its own type.</summary>
    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    public void RecoveryText_IsTheAcceptedPayloadByteForByte(int index)
    {
        var path = Path.Combine(RepositoryPaths.Root(), "test", "vectors", "vs1", "recovery-qr.json");
        var entry = JsonDocument.Parse(File.ReadAllText(path)).RootElement.GetProperty("accepted")[index];

        var text = SetupQr.Text(
            entry.GetProperty("server").GetString()!,
            Guid.Parse(entry.GetProperty("account").GetString()!),
            Convert.FromHexString(entry.GetProperty("code").GetString()!),
            Convert.FromHexString(entry.GetProperty("qsk").GetString()!),
            SetupQr.RecoveryType);

        Assert.Equal(entry.GetProperty("payload").GetString(), text);
    }

    [Fact]
    public void Text_RefusesWhatThePhoneWouldRefuse()
    {
        var userId = Guid.NewGuid();
        Assert.Throws<ArgumentException>(() => SetupQr.Text("https://a.example", userId, new byte[16], new byte[32], "vs-phone-move"));
        Assert.Throws<ArgumentException>(() => SetupQr.Text("https://a.example", userId, new byte[15], new byte[32]));
        Assert.Throws<ArgumentException>(() => SetupQr.Text("https://a.example", userId, new byte[16], new byte[31]));
        string[] servers =
        [
            "http://a.example", "https://a.example/", "https://a.example/x", "https://u@a.example", "https://A.example",
            string.Empty,
        ];
        foreach (var server in servers)
        {
            Assert.Throws<ArgumentException>(() => SetupQr.Text(server, userId, new byte[16], new byte[32]));
        }
    }
}
