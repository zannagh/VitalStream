// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore;
using VitalStream.Authentication.Accounts;
using VitalStream.Core.Data;
using VitalStream.Core.Entities;

namespace VitalStream.Web.Tests.Accounts;

public sealed class AccountRowsTests
{
    [Fact]
    public void Deletion_ListsEveryTableOfTheModel_EachOnce()
    {
        var options = new DbContextOptionsBuilder<VitalStreamDbContext>();
        options.UseVitalStreamPostgres("Host=unused.invalid;Database=unused");
        using var context = new VitalStreamDbContext(options.Options, new AnonymousUser());
        var model = context.Model.GetEntityTypes().Select(e => e.ClrType).Where(t => t != typeof(User)).Select(t => t.Name);
        var listed = AccountRows.Tables.Select(t => t.Entity.Name).ToList();

        Assert.Equal(listed.Count, listed.Distinct().Count());
        Assert.Equal(model.Order(StringComparer.Ordinal), listed.Order(StringComparer.Ordinal));
    }
}
