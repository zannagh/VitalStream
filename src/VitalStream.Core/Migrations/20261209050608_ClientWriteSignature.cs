using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <inheritdoc />
    public partial class ClientWriteSignature : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<byte[]>(
                name: "client_signature",
                table: "write_queue",
                type: "bytea",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "client_signed_at_ms",
                table: "write_queue",
                type: "bigint",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "client_signature",
                table: "write_queue");

            migrationBuilder.DropColumn(
                name: "client_signed_at_ms",
                table: "write_queue");
        }
    }
}
