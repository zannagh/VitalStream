// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Options;
using VitalStream.Authentication.Keys;
using VitalStream.Crypto.Keys;

namespace VitalStream.Web.Tests.Accounts;

public sealed class InstanceKeysTests
{
    [Fact]
    public void Load_ReadsPepperAndQueueSigningKey()
    {
        var lines = TestKeyFile.ValidLines();
        using var keys = InstanceKeys.Load(TestKeyFile.WriteLines(lines));

        Assert.Equal("test-1", keys.Pepper.Id);
        Assert.Equal(Convert.FromBase64String(lines[1]["pepper=".Length..]), keys.Pepper.Export());
        using var expected = SigningKeys.FromSeed(Convert.FromBase64String(lines[2]["qsk=".Length..]));
        Assert.Equal(SigningKeys.PublicKeyBytes(expected), keys.QueueSigningPublicKey);
    }

    [Fact]
    public void Load_RefusesMissingOrMalformedFiles_WithoutRepeatingTheirContent()
    {
        var valid = TestKeyFile.ValidLines();
        string[][] broken =
        [
            [valid[0], valid[1]],
            [valid[0], valid[1], valid[2], "extra=1"],
            [valid[0], valid[1], valid[2], valid[2]],
            ["pepper-id=has space", valid[1], valid[2]],
            [valid[0], "pepper=" + Convert.ToBase64String(new byte[31]), valid[2]],
            [valid[0], valid[1], "qsk=" + Convert.ToBase64String(new byte[33])],
            [valid[0], "pepper=not base64!", valid[2]],
        ];

        var missing = Assert.Throws<OptionsValidationException>(() => InstanceKeys.Load(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))));
        Assert.Contains("VitalStream:Keys:File", missing.Message, StringComparison.Ordinal);
        foreach (var lines in broken)
        {
            var refused = Assert.Throws<OptionsValidationException>(() => InstanceKeys.Load(TestKeyFile.WriteLines(lines)));
            Assert.DoesNotContain(valid[1]["pepper=".Length..], refused.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(valid[2]["qsk=".Length..], refused.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Host_Warns_WhenTheKeyFileIsSharedOrOnTheDataVolume()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var dataVolume = Directory.CreateTempSubdirectory("vitalstream-data-").FullName;
        var shared = Path.Combine(dataVolume, "keys");
        File.WriteAllLines(shared, TestKeyFile.ValidLines());
        File.SetUnixFileMode(shared, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

        Assert.Equal(["other users", "data volume"], WarningsFor(shared, Path.Combine(dataVolume, "setup-token")));
        Assert.Empty(WarningsFor(TestKeyFile.Path, Path.Combine(dataVolume, "setup-token")));
    }

    [Theory]
    [InlineData(0x100 | 0x80 | 0x20, 5u, false)] // 0640, the group is the process's own
    [InlineData(0x100 | 0x80 | 0x20, 7u, true)] // the group is foreign
    [InlineData(0x100 | 0x20, 5u, false)] // 0440 with the pod's fsGroup
    [InlineData(0x100 | 0x20, null, true)] // the group cannot be read: stay careful
    [InlineData(0x100 | 0x20 | 0x10, 5u, true)] // group write
    [InlineData(0x100 | 0x20 | 0x4, 5u, true)] // world-readable
    [InlineData(0x100 | 0x80 | 0x2, 5u, true)] // world-writable
    [InlineData(0x100 | 0x80, 7u, false)] // owner only
    public void SharedKeyFile_IsJudgedByModeAndGroup(int mode, uint? group, bool shared)
    {
        var result = KeyFileAccess.IsShared((UnixFileMode)mode, () => group, () => new HashSet<uint> { 5, 6 });

        Assert.Equal(shared, result);
    }

    [Fact]
    public void Host_DoesNotStart_WithoutTheKeyFile()
    {
        var missing = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        using var factory = TestHost.Create("Production", ("VitalStream:Keys:File", missing));

        var refused = Assert.Throws<OptionsValidationException>(() => factory.CreateClient());

        Assert.Contains("VitalStream:Keys:File", refused.Message, StringComparison.Ordinal);
    }

    private static List<string> WarningsFor(string keyFile, string tokenFile)
    {
        var logs = new LogCapture();
        using var factory = TestHost.Create("Production", ("VitalStream:Keys:File", keyFile), ("VitalStream:Setup:TokenFile", tokenFile))
            .WithWebHostBuilder(builder => builder.ConfigureTestServices(logs.Register));
        using var client = factory.CreateClient();
        return new[] { "other users", "data volume" }.Where(w => logs.Text.Contains(w, StringComparison.Ordinal)).ToList();
    }
}
