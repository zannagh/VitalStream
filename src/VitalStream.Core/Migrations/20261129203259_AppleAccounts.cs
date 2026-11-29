// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <summary>
    /// Adds the Apple accounts linked for Sign in with Apple: one per account, each Apple user identifier at most once,
    /// with the owner trigger every user-owned table has.
    /// </summary>
    public partial class AppleAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "apple_accounts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    subject = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    email = table.Column<string>(type: "character varying(320)", maxLength: 320, nullable: true),
                    is_private_email = table.Column<bool>(type: "boolean", nullable: false),
                    linked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_apple_accounts", x => x.id);
                    table.ForeignKey(
                        name: "FK_apple_accounts_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_apple_accounts_subject",
                table: "apple_accounts",
                column: "subject",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_apple_accounts_user_id",
                table: "apple_accounts",
                column: "user_id",
                unique: true);

            migrationBuilder.Sql("""
                CREATE TRIGGER trg_apple_accounts_owner BEFORE UPDATE OF user_id ON apple_accounts
                    FOR EACH ROW WHEN (OLD.user_id IS DISTINCT FROM NEW.user_id)
                    EXECUTE FUNCTION vitalstream_reject_owner_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER trg_apple_accounts_owner ON apple_accounts;");

            migrationBuilder.DropTable(
                name: "apple_accounts");
        }
    }
}
