// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <summary>Where a webhook started and when it was last caught up, fair turns, and counters of their own.</summary>
    public partial class WebhookHardening : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "caught_up_at",
                table: "webhooks",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_turn_at",
                table: "webhooks",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "start_seq",
                table: "webhooks",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "webhook_usage",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    meter = table.Column<string>(type: "text", nullable: false),
                    scope = table.Column<Guid>(type: "uuid", nullable: false),
                    window_start = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    used = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_webhook_usage", x => new { x.user_id, x.meter, x.scope, x.window_start });
                    table.ForeignKey(
                        name: "FK_webhook_usage_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.Sql("UPDATE webhooks SET caught_up_at = now(), start_seq = cursor;");
            migrationBuilder.Sql("""
                CREATE TRIGGER trg_webhook_usage_owner BEFORE UPDATE OF user_id ON webhook_usage
                    FOR EACH ROW WHEN (OLD.user_id IS DISTINCT FROM NEW.user_id)
                    EXECUTE FUNCTION vitalstream_reject_owner_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "webhook_usage");

            migrationBuilder.DropColumn(
                name: "caught_up_at",
                table: "webhooks");

            migrationBuilder.DropColumn(
                name: "last_turn_at",
                table: "webhooks");

            migrationBuilder.DropColumn(
                name: "start_seq",
                table: "webhooks");
        }
    }
}
