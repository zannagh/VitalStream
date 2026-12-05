// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <inheritdoc />
    public partial class PhoneManifests : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "phone_pin",
                table: "users",
                type: "bytea",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "phone_manifests",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    counter = table.Column<long>(type: "bigint", nullable: false),
                    signed = table.Column<byte[]>(type: "bytea", nullable: false),
                    hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    received_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_phone_manifests", x => new { x.user_id, x.counter });
                    table.ForeignKey(
                        name: "FK_phone_manifests_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.Sql("""
                CREATE TRIGGER trg_phone_manifests_owner BEFORE UPDATE OF user_id ON phone_manifests
                    FOR EACH ROW WHEN (OLD.user_id IS DISTINCT FROM NEW.user_id)
                    EXECUTE FUNCTION vitalstream_reject_owner_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER trg_phone_manifests_owner ON phone_manifests;");
            migrationBuilder.DropTable(
                name: "phone_manifests");

            migrationBuilder.DropColumn(
                name: "phone_pin",
                table: "users");
        }
    }
}
