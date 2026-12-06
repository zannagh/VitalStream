// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <inheritdoc />
    public partial class BrowserReaders : Migration
    {
        private static readonly string[] OwnedTables = ["browser_grants", "browser_reader_requests", "browser_grant_wraps"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "browser_grants",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    request_id = table.Column<Guid>(type: "uuid", nullable: false),
                    signed = table.Column<byte[]>(type: "bytea", nullable: false),
                    groups = table.Column<string[]>(type: "text[]", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    last_used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    stopped_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_browser_grants", x => x.id);
                    table.UniqueConstraint("AK_browser_grants_user_id_id", x => new { x.user_id, x.id });
                    table.ForeignKey(
                        name: "FK_browser_grants_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "browser_reader_requests",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    public_key = table.Column<byte[]>(type: "bytea", nullable: false),
                    secret_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    grant_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_browser_reader_requests", x => x.id);
                    table.ForeignKey(
                        name: "FK_browser_reader_requests_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "browser_grant_wraps",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    grant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    group = table.Column<string>(type: "text", nullable: false),
                    group_epoch = table.Column<long>(type: "bigint", nullable: false),
                    enc = table.Column<byte[]>(type: "bytea", nullable: false),
                    ciphertext = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_browser_grant_wraps", x => x.id);
                    table.ForeignKey(
                        name: "FK_browser_grant_wraps_browser_grants_user_id_grant_id",
                        columns: x => new { x.user_id, x.grant_id },
                        principalTable: "browser_grants",
                        principalColumns: new[] { "user_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_browser_grant_wraps_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_browser_grant_wraps_user_id_grant_id",
                table: "browser_grant_wraps",
                columns: new[] { "user_id", "grant_id" });

            migrationBuilder.CreateIndex(
                name: "IX_browser_reader_requests_user_id_expires_at",
                table: "browser_reader_requests",
                columns: new[] { "user_id", "expires_at" });

            foreach (var table in OwnedTables)
            {
                migrationBuilder.Sql($"""
                    CREATE TRIGGER trg_{table}_owner BEFORE UPDATE OF user_id ON {table}
                        FOR EACH ROW WHEN (OLD.user_id IS DISTINCT FROM NEW.user_id)
                        EXECUTE FUNCTION vitalstream_reject_owner_change();
                    """);
            }
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            foreach (var table in OwnedTables)
            {
                migrationBuilder.Sql($"DROP TRIGGER trg_{table}_owner ON {table};");
            }

            migrationBuilder.DropTable(
                name: "browser_grant_wraps");

            migrationBuilder.DropTable(
                name: "browser_reader_requests");

            migrationBuilder.DropTable(
                name: "browser_grants");
        }
    }
}
