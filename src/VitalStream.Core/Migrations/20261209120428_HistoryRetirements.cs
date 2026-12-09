using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <inheritdoc />
    public partial class HistoryRetirements : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "retirement_id",
                table: "samples",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "history_retirements",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    group = table.Column<string>(type: "text", nullable: false),
                    group_epoch = table.Column<int>(type: "integer", nullable: false),
                    key_epoch = table.Column<long>(type: "bigint", nullable: false),
                    retired = table.Column<int>(type: "integer", nullable: false),
                    high_water_seq = table.Column<long>(type: "bigint", nullable: false),
                    device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    retired_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    restored_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_history_retirements", x => x.id);
                    table.ForeignKey(
                        name: "FK_history_retirements_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_history_retirements_user_id",
                table: "history_retirements",
                column: "user_id");

            migrationBuilder.Sql("""
                CREATE TRIGGER trg_history_retirements_owner BEFORE UPDATE OF user_id ON history_retirements
                    FOR EACH ROW WHEN (OLD.user_id IS DISTINCT FROM NEW.user_id)
                    EXECUTE FUNCTION vitalstream_reject_owner_change();
                """);

            // A sample sealed again under a new data key (the history re-sync) takes a new change number, so readers fetch it
            // again; any other update that neither deletes nor restores keeps its number, as before.
            migrationBuilder.Sql(StampWithDataKey);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(StampWithoutDataKey);
            migrationBuilder.Sql("DROP TRIGGER trg_history_retirements_owner ON history_retirements;");

            migrationBuilder.DropTable(
                name: "history_retirements");

            migrationBuilder.DropColumn(
                name: "retirement_id",
                table: "samples");
        }

        private const string StampWithDataKey = """
            CREATE OR REPLACE FUNCTION vitalstream_stamp_sample_change() RETURNS trigger LANGUAGE plpgsql
                SET search_path = pg_catalog, public, pg_temp AS $$
            BEGIN
                IF TG_OP = 'UPDATE' THEN
                    IF (OLD.deleted_at IS NULL) = (NEW.deleted_at IS NULL) AND OLD.data_key_id IS NOT DISTINCT FROM NEW.data_key_id THEN
                        NEW.change_seq := OLD.change_seq;
                        RETURN NEW;
                    END IF;
                END IF;
                PERFORM pg_advisory_xact_lock(hashtextextended('vitalstream.samples:' || NEW.user_id::text, 0));
                NEW.change_seq := nextval('public.samples_change_seq');
                RETURN NEW;
            END $$;
            """;

        private const string StampWithoutDataKey = """
            CREATE OR REPLACE FUNCTION vitalstream_stamp_sample_change() RETURNS trigger LANGUAGE plpgsql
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
            """;
    }
}
