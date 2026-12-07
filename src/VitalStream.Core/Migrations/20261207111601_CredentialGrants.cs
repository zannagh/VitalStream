using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <inheritdoc />
    public partial class CredentialGrants : Migration
    {
        private static readonly string[] OwnedTables = ["credential_grants", "credential_grant_wraps"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "paused_at",
                table: "api_credentials",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "credential_grants",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    credential_id = table.Column<Guid>(type: "uuid", nullable: false),
                    signed = table.Column<byte[]>(type: "bytea", nullable: false),
                    key_epoch = table.Column<long>(type: "bigint", nullable: false),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_credential_grants", x => x.id);
                    table.UniqueConstraint("AK_credential_grants_user_id_id", x => new { x.user_id, x.id });
                    table.ForeignKey(
                        name: "FK_credential_grants_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "credential_grant_wraps",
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
                    table.PrimaryKey("PK_credential_grant_wraps", x => x.id);
                    table.ForeignKey(
                        name: "FK_credential_grant_wraps_credential_grants_user_id_grant_id",
                        columns: x => new { x.user_id, x.grant_id },
                        principalTable: "credential_grants",
                        principalColumns: new[] { "user_id", "id" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_credential_grant_wraps_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_credential_grant_wraps_user_id_grant_id",
                table: "credential_grant_wraps",
                columns: new[] { "user_id", "grant_id" });

            migrationBuilder.CreateIndex(
                name: "IX_credential_grants_user_id_credential_id",
                table: "credential_grants",
                columns: new[] { "user_id", "credential_id" },
                unique: true);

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
                name: "credential_grant_wraps");

            migrationBuilder.DropTable(
                name: "credential_grants");

            migrationBuilder.DropColumn(
                name: "paused_at",
                table: "api_credentials");
        }
    }
}
