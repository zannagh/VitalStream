// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <summary>The deleted samples by user, group and change, so a feed without stored context rows never walks them.</summary>
    public partial class ContextTombstoneIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "ix_samples_user_id_group_change_seq_deleted",
                table: "samples",
                columns: new[] { "user_id", "group", "change_seq" },
                filter: "deleted_at IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_samples_user_id_group_change_seq_deleted",
                table: "samples");
        }
    }
}
