// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <summary>
    /// Integrity tags on sessions and one-time tokens. Existing rows have none, so they stop working: everyone signs in
    /// again and unused invite and pairing codes are asked for again.
    /// </summary>
    public partial class SessionAndTokenRowTags : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "row_mac",
                table: "sessions",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "row_mac",
                table: "one_time_tokens",
                type: "bytea",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "row_mac",
                table: "sessions");

            migrationBuilder.DropColumn(
                name: "row_mac",
                table: "one_time_tokens");
        }
    }
}
