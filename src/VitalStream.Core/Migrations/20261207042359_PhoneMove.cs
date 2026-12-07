using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <inheritdoc />
    public partial class PhoneMove : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "superseded_at",
                table: "users",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "superseded_manifest",
                table: "users",
                type: "bytea",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "phone_key_seals",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    is_recovery = table.Column<bool>(type: "boolean", nullable: false),
                    key_epoch = table.Column<long>(type: "bigint", nullable: false),
                    target = table.Column<string>(type: "text", nullable: false),
                    group_epoch = table.Column<long>(type: "bigint", nullable: false),
                    public_key = table.Column<byte[]>(type: "bytea", nullable: false),
                    recovery_id = table.Column<Guid>(type: "uuid", nullable: true),
                    verifier = table.Column<byte[]>(type: "bytea", nullable: true),
                    @sealed = table.Column<byte[]>(name: "sealed", type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_phone_key_seals", x => new { x.user_id, x.id });
                    table.ForeignKey(
                        name: "FK_phone_key_seals_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_phone_key_seals_user_id_key_epoch_target_group_epoch",
                table: "phone_key_seals",
                columns: new[] { "user_id", "key_epoch", "target", "group_epoch" },
                unique: true);

            migrationBuilder.Sql("""
                CREATE TRIGGER trg_phone_key_seals_owner BEFORE UPDATE OF user_id ON phone_key_seals
                    FOR EACH ROW WHEN (OLD.user_id IS DISTINCT FROM NEW.user_id)
                    EXECUTE FUNCTION vitalstream_reject_owner_change();
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER trg_phone_key_seals_owner ON phone_key_seals;");
            migrationBuilder.DropTable(
                name: "phone_key_seals");

            migrationBuilder.DropColumn(
                name: "superseded_at",
                table: "users");

            migrationBuilder.DropColumn(
                name: "superseded_manifest",
                table: "users");
        }
    }
}
