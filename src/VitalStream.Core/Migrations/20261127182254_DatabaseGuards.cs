// Copyright (c) 2026 zannagh.
// Licensed under the MIT License. See LICENSE in the project root for license information.

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <summary>
    /// Adds the change feed column and the triggers. The EF model does not describe the triggers, so they are written by hand;
    /// a later migration that adds a user-owned table must add its owner trigger.
    /// </summary>
    public partial class DatabaseGuards : Migration
    {
        private const string RejectOwnerChangeFunction = """
            CREATE FUNCTION vitalstream_reject_owner_change() RETURNS trigger LANGUAGE plpgsql
                SET search_path = pg_catalog, public, pg_temp AS $$
            BEGIN
                RAISE EXCEPTION 'The owner of a row in % cannot be changed.', TG_TABLE_NAME
                    USING ERRCODE = 'restrict_violation';
            END $$;
            """;

        // Numbers existing samples in upload order. It must run before the trigger exists: on an update that neither
        // deletes nor restores, the trigger keeps the old number.
        private const string CreateAndBackfillChangeSequence = """
            CREATE SEQUENCE samples_change_seq AS bigint;

            UPDATE samples SET change_seq = numbered.seq
            FROM (
                SELECT ordered.user_id, ordered.uuid, nextval('public.samples_change_seq') AS seq
                FROM (SELECT user_id, uuid FROM samples ORDER BY uploaded_at, user_id, uuid) AS ordered
            ) AS numbered
            WHERE samples.user_id = numbered.user_id AND samples.uuid = numbered.uuid;
            """;

        // The lock is held until commit, so one user's numbers become visible in increasing order. Without it, a reader
        // could see a higher number first and then skip the lower one forever.
        private const string StampSampleChange = """
            CREATE FUNCTION vitalstream_stamp_sample_change() RETURNS trigger LANGUAGE plpgsql
                SET search_path = pg_catalog, public, pg_temp AS $$
            BEGIN
                IF TG_OP = 'UPDATE' THEN
                    IF (OLD.deleted_at IS NULL) = (NEW.deleted_at IS NULL) THEN
                        NEW.change_seq := OLD.change_seq;
                        RETURN NEW;
                    END IF;
                END IF;
                PERFORM pg_advisory_xact_lock(hashtextextended('vitalstream.samples:' || NEW.user_id::text, 0));
                NEW.change_seq := nextval('public.samples_change_seq');
                RETURN NEW;
            END $$;

            CREATE TRIGGER trg_samples_change_seq BEFORE INSERT OR UPDATE ON samples
                FOR EACH ROW EXECUTE FUNCTION vitalstream_stamp_sample_change();
            """;

        private static readonly (string Table, string OwnerColumn)[] OwnedTables =
        [
            ("users", "id"),
            ("group_keys", "user_id"),
            ("key_wraps", "user_id"),
            ("passkeys", "user_id"),
            ("one_time_tokens", "user_id"),
            ("devices", "user_id"),
            ("api_credentials", "user_id"),
            ("data_keys", "user_id"),
            ("samples", "user_id"),
            ("upload_batches", "user_id"),
            ("write_queue", "user_id"),
            ("pending_deletes", "user_id"),
        ];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(RejectOwnerChangeFunction);
            foreach (var (table, column) in OwnedTables)
            {
                migrationBuilder.Sql($"""
                    CREATE TRIGGER trg_{table}_owner BEFORE UPDATE OF {column} ON {table}
                        FOR EACH ROW WHEN (OLD.{column} IS DISTINCT FROM NEW.{column})
                        EXECUTE FUNCTION vitalstream_reject_owner_change();
                    """);
            }

            // The default only satisfies ADD COLUMN; from here on the trigger assigns every value.
            migrationBuilder.AddColumn<long>(
                name: "change_seq",
                table: "samples",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateIndex(
                name: "IX_samples_user_id_change_seq",
                table: "samples",
                columns: new[] { "user_id", "change_seq" });

            migrationBuilder.Sql(CreateAndBackfillChangeSequence);
            migrationBuilder.Sql(StampSampleChange);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER trg_samples_change_seq ON samples;
                DROP FUNCTION vitalstream_stamp_sample_change();
                DROP SEQUENCE samples_change_seq;
                """);

            foreach (var (table, _) in OwnedTables)
            {
                migrationBuilder.Sql($"DROP TRIGGER trg_{table}_owner ON {table};");
            }

            migrationBuilder.Sql("DROP FUNCTION vitalstream_reject_owner_change();");

            migrationBuilder.DropIndex(
                name: "IX_samples_user_id_change_seq",
                table: "samples");

            migrationBuilder.DropColumn(
                name: "change_seq",
                table: "samples");
        }
    }
}
