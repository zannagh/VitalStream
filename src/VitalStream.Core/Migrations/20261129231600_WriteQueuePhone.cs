// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <summary>
    /// The phone's side of the write queue: the times of a create (to match the sample when it comes back), the target
    /// of a delete, why a phone rejected a write, and when the owner was told an applied write never came back.
    /// </summary>
    public partial class WriteQueuePhone : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "end_us",
                table: "write_queue",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "rejection",
                table: "write_queue",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "start_us",
                table: "write_queue",
                type: "bigint",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "target_sample_uuid",
                table: "write_queue",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "unverified_notice_at",
                table: "write_queue",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "end_us",
                table: "write_queue");

            migrationBuilder.DropColumn(
                name: "rejection",
                table: "write_queue");

            migrationBuilder.DropColumn(
                name: "start_us",
                table: "write_queue");

            migrationBuilder.DropColumn(
                name: "target_sample_uuid",
                table: "write_queue");

            migrationBuilder.DropColumn(
                name: "unverified_notice_at",
                table: "write_queue");
        }
    }
}
