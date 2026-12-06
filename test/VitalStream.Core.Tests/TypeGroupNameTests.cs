// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;
using VitalStream.Crypto.TypeGroups;

namespace VitalStream.Core.Tests;

/// <summary>
/// The group name is bound into the encryption, so the database must hold exactly the names of the crypto suite's map.
/// </summary>
public sealed class TypeGroupNameTests
{
    [Fact]
    public void EveryGroupColumn_WritesExactlyTheCryptoNames()
    {
        var options = new DbContextOptionsBuilder<VitalStreamDbContext>();
        options.UseVitalStreamPostgres("Host=unused.invalid;Database=unused");
        using var context = new VitalStreamDbContext(options.Options, new AnonymousUser());
        var columns = context.Model.GetEntityTypes()
            .SelectMany(e => e.GetProperties())
            .Where(p => (Nullable.GetUnderlyingType(p.ClrType) ?? p.ClrType) == typeof(TypeGroup))
            .ToList();
        var cryptoNames = Vs1TypeGroups.Groups.Order(StringComparer.Ordinal).ToList();

        Assert.Equal(6, columns.Count);
        Assert.All(columns, column =>
        {
            var converter = column.GetTypeMapping().Converter!;
            var written = Enum.GetValues<TypeGroup>().Select(g => (string)converter.ConvertToProvider(g)!).ToList();

            // Ordinal on both sides: a difference in case, a missing group or an extra one fails.
            Assert.Equal(cryptoNames, written.Order(StringComparer.Ordinal), StringComparer.Ordinal);
            Assert.All(written, name => Assert.Equal(name, (string)converter.ConvertToProvider(converter.ConvertFromProvider(name))!));
        });
    }

    [Fact]
    public void EverySampleTypesGroup_HasAnEntityValue()
    {
        Assert.All(
            Vs1TypeGroups.GroupByType.Values,
            name => Assert.Equal(name, TypeGroupNames.NameOf(TypeGroupNames.Parse(name)), StringComparer.Ordinal));
    }

    [Theory]
    [InlineData("Activity")]
    [InlineData("ACTIVITY")]
    [InlineData("0")]
    [InlineData("unknown")]
    public void Parse_AcceptsOnlyTheExactName(string name)
    {
        Assert.Throws<ArgumentException>(() => TypeGroupNames.Parse(name));
    }

    [PostgresFact]
    [Trait("Db", "Postgres")]
    public async Task StoredRows_HoldTheCryptoName()
    {
        using var accounts = await TwoAccounts.CreateAsync();
        await using var context = accounts.Database.CreateContext(null);

        var stored = await context.Database.SqlQuery<string>(
            $"""
            SELECT "group" AS "Value" FROM group_keys UNION ALL SELECT "group" FROM key_wraps
            UNION ALL SELECT "group" FROM data_keys UNION ALL SELECT "group" FROM samples
            UNION ALL SELECT "group" FROM notices
            """).ToListAsync();

        Assert.Equal(10, stored.Count);
        Assert.All(stored, name => Assert.Equal("activity", name, StringComparer.Ordinal));
    }
}
