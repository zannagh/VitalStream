// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <summary>
    /// Which location records a webhook sends: visits and moves from change 0 for every existing hook, no track points,
    /// and no collect window. A record type sent only after the change number in its column.
    /// </summary>
    public partial class WebhookLocationEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(name: "visits_after", table: "webhooks", type: "bigint", nullable: true);
            migrationBuilder.AddColumn<long>(name: "moves_after", table: "webhooks", type: "bigint", nullable: true);
            migrationBuilder.AddColumn<long>(name: "tracks_after", table: "webhooks", type: "bigint", nullable: true);
            migrationBuilder.AddColumn<int>(name: "collect_minutes", table: "webhooks", type: "integer", nullable: false, defaultValue: 0);
            migrationBuilder.Sql("UPDATE webhooks SET visits_after = 0, moves_after = 0;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "visits_after", table: "webhooks");
            migrationBuilder.DropColumn(name: "moves_after", table: "webhooks");
            migrationBuilder.DropColumn(name: "tracks_after", table: "webhooks");
            migrationBuilder.DropColumn(name: "collect_minutes", table: "webhooks");
        }
    }
}
