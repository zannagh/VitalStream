// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <summary>Lets a notice name the device it is about; the foreign key includes the owner, as everywhere.</summary>
    public partial class DeviceNotices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "device_id",
                table: "notices",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_notices_user_id_device_id",
                table: "notices",
                columns: new[] { "user_id", "device_id" });

            migrationBuilder.AddForeignKey(
                name: "FK_notices_devices_user_id_device_id",
                table: "notices",
                columns: new[] { "user_id", "device_id" },
                principalTable: "devices",
                principalColumns: new[] { "user_id", "id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_notices_devices_user_id_device_id",
                table: "notices");

            migrationBuilder.DropIndex(
                name: "IX_notices_user_id_device_id",
                table: "notices");

            migrationBuilder.DropColumn(
                name: "device_id",
                table: "notices");
        }
    }
}
