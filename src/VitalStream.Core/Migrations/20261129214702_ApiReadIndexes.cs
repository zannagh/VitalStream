// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <summary>
    /// Indexes for the API reads. The change feed reads each readable group by (user, group, change), so a credential
    /// never walks rows of groups it cannot read. Range queries find samples that started before the range and still
    /// run through its start with a GiST index on the open span (start, end), so they need no fixed lookback and never
    /// walk older history. The span is a numrange: an int8range would overflow on an end at the largest bigint, and
    /// an open span is empty for an instant sample, which then never matches, as it should not.
    /// </summary>
    public partial class ApiReadIndexes : Migration
    {
        // Queries must spell the span exactly like this to use the index (see SampleQueries in the API reads).
        private const string SpanExpression = "numrange(start_us::numeric, end_us::numeric, '()')";

        // btree_gist adds GiST operator classes for uuid and text. It is a trusted extension, so the role that applies
        // migrations needs only CREATE on the database.
        private const string CreateSpanIndex = $"""
            CREATE EXTENSION IF NOT EXISTS btree_gist;
            CREATE INDEX "IX_samples_user_id_type_span" ON samples USING gist (user_id, type, ({SpanExpression}));
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_samples_user_id_group_change_seq",
                table: "samples",
                columns: new[] { "user_id", "group", "change_seq" });
            migrationBuilder.Sql(CreateSpanIndex);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""DROP INDEX "IX_samples_user_id_type_span";""");
            migrationBuilder.DropIndex(
                name: "IX_samples_user_id_group_change_seq",
                table: "samples");
        }
    }
}
