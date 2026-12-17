using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <inheritdoc />
    public partial class RemoveServerKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Every account's phone holds its keys. Wraps that opened a server-held root key go; a row still marked as
            // server-keyed (none in production) becomes phone-keyed, the only kind there is now.
            migrationBuilder.Sql("DELETE FROM key_wraps WHERE kind IN ('Passphrase', 'Recovery');");
            migrationBuilder.Sql("UPDATE users SET key_authority = 'Phone' WHERE key_authority <> 'Phone';");

            migrationBuilder.DropColumn(
                name: "context_data_enabled",
                table: "users");

            migrationBuilder.DropColumn(
                name: "identity_public_key",
                table: "users");

            migrationBuilder.DropColumn(
                name: "manifest",
                table: "users");

            migrationBuilder.DropColumn(
                name: "wrapped_identity_key",
                table: "users");

            migrationBuilder.DropColumn(
                name: "pepper_id",
                table: "key_wraps");

            migrationBuilder.AlterColumn<string>(
                name: "key_authority",
                table: "users",
                type: "text",
                nullable: false,
                defaultValue: "Phone",
                oldClrType: typeof(string),
                oldType: "text",
                oldDefaultValue: "Server");
        }

        /// <inheritdoc />
        /// <remarks>
        /// Restores the schema only: the dropped columns come back empty (context data off), and the deleted passphrase and
        /// recovery wraps and the old key authorities are not restored.
        /// </remarks>
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "key_authority",
                table: "users",
                type: "text",
                nullable: false,
                defaultValue: "Server",
                oldClrType: typeof(string),
                oldType: "text",
                oldDefaultValue: "Phone");

            migrationBuilder.AddColumn<bool>(
                name: "context_data_enabled",
                table: "users",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<byte[]>(
                name: "identity_public_key",
                table: "users",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "manifest",
                table: "users",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<byte[]>(
                name: "wrapped_identity_key",
                table: "users",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "pepper_id",
                table: "key_wraps",
                type: "text",
                nullable: true);
        }
    }
}
