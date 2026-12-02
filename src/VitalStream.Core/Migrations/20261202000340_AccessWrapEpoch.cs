// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <summary>
    /// The key epoch of an API credential's access wrap under its secret, kept apart from the credential's own key epoch
    /// so a full key change can carry the credential forward without its secret. Existing rows get their key epoch.
    /// </summary>
    public partial class AccessWrapEpoch : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "access_wrap_epoch",
                table: "api_credentials",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.Sql("UPDATE api_credentials SET access_wrap_epoch = key_epoch;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "access_wrap_epoch",
                table: "api_credentials");
        }
    }
}
