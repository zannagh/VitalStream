// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <summary>
    /// Per-account totals of stored payloads and per-device daily upload counters, both kept by statement triggers on
    /// samples (so every path counts: uploads, purges, resets, bulk SQL) and read by the upload budgets instead of
    /// counting samples. The app role can write these rows but cannot disable the triggers.
    /// </summary>
    public partial class UploadBudgets : Migration
    {
        private const string CountStored = """
            CREATE FUNCTION vitalstream_count_stored() RETURNS trigger LANGUAGE plpgsql
                SET search_path = pg_catalog, public, pg_temp AS $$
            BEGIN
                IF TG_OP IN ('UPDATE', 'DELETE') THEN
                    UPDATE users u SET stored_samples = u.stored_samples - d.n, stored_bytes = u.stored_bytes - d.b
                    FROM (SELECT user_id, count(*) AS n, sum(octet_length(ciphertext)) AS b
                          FROM old_rows WHERE ciphertext IS NOT NULL GROUP BY user_id) d
                    WHERE u.id = d.user_id;
                END IF;
                IF TG_OP IN ('INSERT', 'UPDATE') THEN
                    UPDATE users u SET stored_samples = u.stored_samples + d.n, stored_bytes = u.stored_bytes + d.b
                    FROM (SELECT user_id, count(*) AS n, sum(octet_length(ciphertext)) AS b
                          FROM new_rows WHERE ciphertext IS NOT NULL GROUP BY user_id) d
                    WHERE u.id = d.user_id;
                END IF;
                IF TG_OP = 'INSERT' THEN
                    INSERT INTO upload_days AS t (user_id, device_id, day, samples, bytes)
                    SELECT user_id, uploaded_by_device, (uploaded_at AT TIME ZONE 'UTC')::date,
                           count(*), coalesce(sum(octet_length(ciphertext)), 0)
                    FROM new_rows GROUP BY 1, 2, 3
                    ON CONFLICT (user_id, device_id, day)
                    DO UPDATE SET samples = t.samples + EXCLUDED.samples, bytes = t.bytes + EXCLUDED.bytes;
                END IF;
                RETURN NULL;
            END $$;

            CREATE TRIGGER trg_samples_stored_insert AFTER INSERT ON samples
                REFERENCING NEW TABLE AS new_rows FOR EACH STATEMENT EXECUTE FUNCTION vitalstream_count_stored();
            CREATE TRIGGER trg_samples_stored_update AFTER UPDATE ON samples
                REFERENCING OLD TABLE AS old_rows NEW TABLE AS new_rows FOR EACH STATEMENT EXECUTE FUNCTION vitalstream_count_stored();
            CREATE TRIGGER trg_samples_stored_delete AFTER DELETE ON samples
                REFERENCING OLD TABLE AS old_rows FOR EACH STATEMENT EXECUTE FUNCTION vitalstream_count_stored();
            CREATE TRIGGER trg_upload_days_owner BEFORE UPDATE OF user_id ON upload_days
                FOR EACH ROW WHEN (OLD.user_id IS DISTINCT FROM NEW.user_id)
                EXECUTE FUNCTION vitalstream_reject_owner_change();

            UPDATE users u SET stored_samples = d.n, stored_bytes = d.b
            FROM (SELECT user_id, count(*) AS n, sum(octet_length(ciphertext)) AS b
                  FROM samples WHERE ciphertext IS NOT NULL GROUP BY user_id) d
            WHERE u.id = d.user_id;
            INSERT INTO upload_days (user_id, device_id, day, samples, bytes)
            SELECT user_id, uploaded_by_device, (uploaded_at AT TIME ZONE 'UTC')::date,
                   count(*), coalesce(sum(octet_length(ciphertext)), 0)
            FROM samples WHERE uploaded_at >= now() - interval '2 days' GROUP BY 1, 2, 3;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<long>(
                name: "stored_bytes",
                table: "users",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "stored_samples",
                table: "users",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateTable(
                name: "upload_days",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    day = table.Column<DateOnly>(type: "date", nullable: false),
                    samples = table.Column<long>(type: "bigint", nullable: false),
                    bytes = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_upload_days", x => new { x.user_id, x.device_id, x.day });
                    table.ForeignKey(
                        name: "FK_upload_days_devices_user_id_device_id",
                        columns: x => new { x.user_id, x.device_id },
                        principalTable: "devices",
                        principalColumns: new[] { "user_id", "id" });
                    table.ForeignKey(
                        name: "FK_upload_days_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.Sql(CountStored);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER trg_upload_days_owner ON upload_days;
                DROP TRIGGER trg_samples_stored_insert ON samples;
                DROP TRIGGER trg_samples_stored_update ON samples;
                DROP TRIGGER trg_samples_stored_delete ON samples;
                DROP FUNCTION vitalstream_count_stored();
                """);

            migrationBuilder.DropTable(
                name: "upload_days");

            migrationBuilder.DropColumn(
                name: "stored_bytes",
                table: "users");

            migrationBuilder.DropColumn(
                name: "stored_samples",
                table: "users");
        }
    }
}
