// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <summary>
    /// Whether a webhook sends a workout's start and end (<c>VitalStreamContextWorkout</c>): off (null) for every
    /// existing hook, whose receiver was not made for the type; a new hook gets them by default.
    /// </summary>
    public partial class WebhookWorkoutEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "workouts_after",
                table: "webhooks",
                type: "bigint",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "workouts_after",
                table: "webhooks");
        }
    }
}
