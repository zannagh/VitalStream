// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <summary>
    /// Per-account totals of stored payloads, kept by statement triggers on samples (so every path counts: uploads,
    /// purges, resets, bulk SQL), and an index for the daily upload budget. The app role can update users but cannot
    /// disable the triggers.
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
                RETURN NULL;
            END $$;

            CREATE TRIGGER trg_samples_stored_insert AFTER INSERT ON samples
                REFERENCING NEW TABLE AS new_rows FOR EACH STATEMENT EXECUTE FUNCTION vitalstream_count_stored();
            CREATE TRIGGER trg_samples_stored_update AFTER UPDATE ON samples
                REFERENCING OLD TABLE AS old_rows NEW TABLE AS new_rows FOR EACH STATEMENT EXECUTE FUNCTION vitalstream_count_stored();
            CREATE TRIGGER trg_samples_stored_delete AFTER DELETE ON samples
                REFERENCING OLD TABLE AS old_rows FOR EACH STATEMENT EXECUTE FUNCTION vitalstream_count_stored();

            UPDATE users u SET stored_samples = d.n, stored_bytes = d.b
            FROM (SELECT user_id, count(*) AS n, sum(octet_length(ciphertext)) AS b
                  FROM samples WHERE ciphertext IS NOT NULL GROUP BY user_id) d
            WHERE u.id = d.user_id;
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

            migrationBuilder.CreateIndex(
                name: "IX_samples_user_id_uploaded_at",
                table: "samples",
                columns: new[] { "user_id", "uploaded_at" });

            migrationBuilder.Sql(CountStored);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER trg_samples_stored_insert ON samples;
                DROP TRIGGER trg_samples_stored_update ON samples;
                DROP TRIGGER trg_samples_stored_delete ON samples;
                DROP FUNCTION vitalstream_count_stored();
                """);

            migrationBuilder.DropIndex(
                name: "IX_samples_user_id_uploaded_at",
                table: "samples");

            migrationBuilder.DropColumn(
                name: "stored_bytes",
                table: "users");

            migrationBuilder.DropColumn(
                name: "stored_samples",
                table: "users");
        }
    }
}
