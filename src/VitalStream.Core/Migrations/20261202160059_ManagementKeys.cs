// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <summary>Management keys: what they seal webhook keys to, and which webhooks they made.</summary>
    public partial class ManagementKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "created_by",
                table: "webhooks",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "escrow_public_key",
                table: "api_credentials",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "issued_by",
                table: "api_credentials",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "sealed_key_hash",
                table: "api_credentials",
                type: "bytea",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "created_by",
                table: "webhooks");

            migrationBuilder.DropColumn(
                name: "escrow_public_key",
                table: "api_credentials");

            migrationBuilder.DropColumn(
                name: "issued_by",
                table: "api_credentials");

            migrationBuilder.DropColumn(
                name: "sealed_key_hash",
                table: "api_credentials");
        }
    }
}
