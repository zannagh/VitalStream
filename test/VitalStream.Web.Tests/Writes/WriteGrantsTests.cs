// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.Extensions.Options;
using VitalStream.Authentication.Keys;
using VitalStream.Authentication.Writes;

namespace VitalStream.Web.Tests.Writes;

/// <summary>The write grant file outside the database: durable across restarts, per account, and closed when missing.</summary>
public sealed class WriteGrantsTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "vitalstream-grants-" + Guid.NewGuid().ToString("N"));

    private string FilePath => Path.Combine(directory, "write-grants.json");

    [Fact]
    public void Grants_SurviveARestart_AndAreBoundToTheirAccount()
    {
        var (credential, user) = (Guid.NewGuid(), Guid.NewGuid());
        New().Grant(credential, user);

        var restarted = New();

        Assert.True(restarted.Allows(credential, user));
        Assert.False(restarted.Allows(credential, Guid.NewGuid()));
        Assert.False(restarted.Allows(Guid.NewGuid(), user));
    }

    [Fact]
    public void Withdraw_RemovesOnlyThatAccountsCredential()
    {
        var (credential, user) = (Guid.NewGuid(), Guid.NewGuid());
        var grants = New();
        grants.Grant(credential, user);

        grants.Withdraw(credential, Guid.NewGuid());
        Assert.True(New().Allows(credential, user));
        grants.Withdraw(credential, user);

        Assert.False(grants.Allows(credential, user));
        Assert.False(New().Allows(credential, user));
    }

    [Fact]
    public void WithdrawAccount_RemovesEveryCredentialOfThatAccount_AndNoOther()
    {
        var (user, other) = (Guid.NewGuid(), Guid.NewGuid());
        var (a, b, c) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var grants = New();
        grants.Grant(a, user);
        grants.Grant(b, user);
        grants.Grant(c, other);

        grants.WithdrawAccount(user);

        var restarted = New();
        Assert.False(restarted.Allows(a, user));
        Assert.False(restarted.Allows(b, user));
        Assert.True(restarted.Allows(c, other));
    }

    [Fact]
    public void MissingFile_GrantsNothing()
    {
        var (credential, user) = (Guid.NewGuid(), Guid.NewGuid());
        New().Grant(credential, user);
        File.Delete(FilePath);

        Assert.False(New().Allows(credential, user));
    }

    public void Dispose()
    {
        if (File.Exists(FilePath))
        {
            File.Delete(FilePath);
        }

        if (Directory.Exists(directory))
        {
            Directory.Delete(directory);
        }
    }

    private WriteGrants New() => new(Options.Create(new InstanceKeyOptions { WriteGrantFile = FilePath }), TimeProvider.System);
}
