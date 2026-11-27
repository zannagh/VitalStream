using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace VitalStream.Core.Migrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "users",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    is_owner = table.Column<bool>(type: "boolean", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    key_epoch = table.Column<int>(type: "integer", nullable: false),
                    identity_public_key = table.Column<byte[]>(type: "bytea", nullable: true),
                    wrapped_identity_key = table.Column<byte[]>(type: "bytea", nullable: true),
                    manifest = table.Column<byte[]>(type: "bytea", nullable: true),
                    manifest_counter = table.Column<long>(type: "bigint", nullable: false),
                    reset_due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    delete_due_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_users", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "api_credentials",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "text", nullable: false),
                    verifier = table.Column<byte[]>(type: "bytea", nullable: false),
                    scopes = table.Column<string[]>(type: "text[]", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_api_credentials", x => x.id);
                    table.UniqueConstraint("AK_api_credentials_user_id_id", x => new { x.user_id, x.id });
                    table.ForeignKey(
                        name: "FK_api_credentials_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "devices",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    model = table.Column<string>(type: "text", nullable: false),
                    os_version = table.Column<string>(type: "text", nullable: false),
                    public_key = table.Column<byte[]>(type: "bytea", nullable: false),
                    token_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    token_generation = table.Column<int>(type: "integer", nullable: false),
                    pending_token_hash = table.Column<byte[]>(type: "bytea", nullable: true),
                    retired_token_hash = table.Column<byte[]>(type: "bytea", nullable: true),
                    promoted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    revoked_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_devices", x => x.id);
                    table.UniqueConstraint("AK_devices_user_id_id", x => new { x.user_id, x.id });
                    table.ForeignKey(
                        name: "FK_devices_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "group_keys",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    group = table.Column<string>(type: "text", nullable: false),
                    group_epoch = table.Column<int>(type: "integer", nullable: false),
                    public_key = table.Column<byte[]>(type: "bytea", nullable: false),
                    wrapped_private_key = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_group_keys", x => new { x.user_id, x.group, x.group_epoch });
                    table.ForeignKey(
                        name: "FK_group_keys_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "one_time_tokens",
                columns: table => new
                {
                    id_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    purpose = table.Column<string>(type: "text", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    used_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_one_time_tokens", x => x.id_hash);
                    table.CheckConstraint("ck_one_time_tokens_owner", "(purpose = 'Setup') = (user_id IS NULL)");
                    table.ForeignKey(
                        name: "FK_one_time_tokens_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "passkeys",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    credential_id = table.Column<byte[]>(type: "bytea", nullable: false),
                    public_key = table.Column<byte[]>(type: "bytea", nullable: false),
                    sign_count = table.Column<long>(type: "bigint", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_passkeys", x => x.id);
                    table.ForeignKey(
                        name: "FK_passkeys_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "upload_batches",
                columns: table => new
                {
                    device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    batch_id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    content_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    result_counts = table.Column<string>(type: "jsonb", nullable: false),
                    rejected_uuids = table.Column<Guid[]>(type: "uuid[]", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_upload_batches", x => new { x.device_id, x.batch_id });
                    table.ForeignKey(
                        name: "FK_upload_batches_devices_user_id_device_id",
                        columns: x => new { x.user_id, x.device_id },
                        principalTable: "devices",
                        principalColumns: new[] { "user_id", "id" });
                    table.ForeignKey(
                        name: "FK_upload_batches_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "write_queue",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    credential_id = table.Column<Guid>(type: "uuid", nullable: false),
                    idempotency_key = table.Column<string>(type: "text", nullable: false),
                    operation = table.Column<string>(type: "text", nullable: false),
                    type = table.Column<string>(type: "text", nullable: false),
                    tier = table.Column<string>(type: "text", nullable: false),
                    confirmation = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    hpke_enc = table.Column<byte[]>(type: "bytea", nullable: false),
                    payload_ciphertext = table.Column<byte[]>(type: "bytea", nullable: false),
                    payload_hash = table.Column<byte[]>(type: "bytea", nullable: false),
                    signature = table.Column<byte[]>(type: "bytea", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    lease_expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    applied_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    applied_sample_uuid = table.Column<Guid>(type: "uuid", nullable: true),
                    verified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_write_queue", x => x.id);
                    table.ForeignKey(
                        name: "FK_write_queue_api_credentials_user_id_credential_id",
                        columns: x => new { x.user_id, x.credential_id },
                        principalTable: "api_credentials",
                        principalColumns: new[] { "user_id", "id" });
                    table.ForeignKey(
                        name: "FK_write_queue_devices_user_id_device_id",
                        columns: x => new { x.user_id, x.device_id },
                        principalTable: "devices",
                        principalColumns: new[] { "user_id", "id" });
                    table.ForeignKey(
                        name: "FK_write_queue_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "data_keys",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    group = table.Column<string>(type: "text", nullable: false),
                    group_epoch = table.Column<int>(type: "integer", nullable: false),
                    hpke_enc = table.Column<byte[]>(type: "bytea", nullable: false),
                    wrapped_dek = table.Column<byte[]>(type: "bytea", nullable: false),
                    commit_tag = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_data_keys", x => x.id);
                    table.UniqueConstraint("AK_data_keys_user_id_id_group", x => new { x.user_id, x.id, x.group });
                    table.ForeignKey(
                        name: "FK_data_keys_group_keys_user_id_group_group_epoch",
                        columns: x => new { x.user_id, x.group, x.group_epoch },
                        principalTable: "group_keys",
                        principalColumns: new[] { "user_id", "group", "group_epoch" });
                    table.ForeignKey(
                        name: "FK_data_keys_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "key_wraps",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    group = table.Column<string>(type: "text", nullable: true),
                    group_epoch = table.Column<int>(type: "integer", nullable: true),
                    credential_id = table.Column<Guid>(type: "uuid", nullable: true),
                    key_epoch = table.Column<int>(type: "integer", nullable: false),
                    kdf = table.Column<string>(type: "jsonb", nullable: false),
                    pepper_id = table.Column<string>(type: "text", nullable: true),
                    salt = table.Column<byte[]>(type: "bytea", nullable: true),
                    nonce = table.Column<byte[]>(type: "bytea", nullable: false),
                    ciphertext = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_key_wraps", x => x.id);
                    table.CheckConstraint("ck_key_wraps_credential", "(kind = 'Credential') = (credential_id IS NOT NULL)");
                    table.CheckConstraint("ck_key_wraps_group_epoch", "(\"group\" IS NULL) = (group_epoch IS NULL)");
                    table.CheckConstraint("ck_key_wraps_target", "(kind = 'Credential') = (\"group\" IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_key_wraps_api_credentials_user_id_credential_id",
                        columns: x => new { x.user_id, x.credential_id },
                        principalTable: "api_credentials",
                        principalColumns: new[] { "user_id", "id" });
                    table.ForeignKey(
                        name: "FK_key_wraps_group_keys_user_id_group_group_epoch",
                        columns: x => new { x.user_id, x.group, x.group_epoch },
                        principalTable: "group_keys",
                        principalColumns: new[] { "user_id", "group", "group_epoch" });
                    table.ForeignKey(
                        name: "FK_key_wraps_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "samples",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    uuid = table.Column<Guid>(type: "uuid", nullable: false),
                    type = table.Column<string>(type: "text", nullable: false),
                    group = table.Column<string>(type: "text", nullable: false),
                    start_us = table.Column<long>(type: "bigint", nullable: false),
                    end_us = table.Column<long>(type: "bigint", nullable: false),
                    source_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payload_version = table.Column<int>(type: "integer", nullable: false),
                    data_key_id = table.Column<Guid>(type: "uuid", nullable: false),
                    nonce = table.Column<byte[]>(type: "bytea", nullable: true),
                    ciphertext = table.Column<byte[]>(type: "bytea", nullable: true),
                    uploaded_by_device = table.Column<Guid>(type: "uuid", nullable: false),
                    write_credential_id = table.Column<Guid>(type: "uuid", nullable: true),
                    uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    delete_requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    deleted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    change_seq = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_samples", x => new { x.user_id, x.uuid });
                    table.CheckConstraint("ck_samples_time_range", "end_us >= start_us");
                    table.ForeignKey(
                        name: "FK_samples_api_credentials_user_id_write_credential_id",
                        columns: x => new { x.user_id, x.write_credential_id },
                        principalTable: "api_credentials",
                        principalColumns: new[] { "user_id", "id" });
                    table.ForeignKey(
                        name: "FK_samples_data_keys_user_id_data_key_id_group",
                        columns: x => new { x.user_id, x.data_key_id, x.group },
                        principalTable: "data_keys",
                        principalColumns: new[] { "user_id", "id", "group" });
                    table.ForeignKey(
                        name: "FK_samples_devices_user_id_uploaded_by_device",
                        columns: x => new { x.user_id, x.uploaded_by_device },
                        principalTable: "devices",
                        principalColumns: new[] { "user_id", "id" });
                    table.ForeignKey(
                        name: "FK_samples_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "pending_deletes",
                columns: table => new
                {
                    device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sample_uuid = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    requested_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_pending_deletes", x => new { x.device_id, x.sample_uuid });
                    table.ForeignKey(
                        name: "FK_pending_deletes_devices_user_id_device_id",
                        columns: x => new { x.user_id, x.device_id },
                        principalTable: "devices",
                        principalColumns: new[] { "user_id", "id" });
                    table.ForeignKey(
                        name: "FK_pending_deletes_samples_user_id_sample_uuid",
                        columns: x => new { x.user_id, x.sample_uuid },
                        principalTable: "samples",
                        principalColumns: new[] { "user_id", "uuid" },
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_pending_deletes_users_user_id",
                        column: x => x.user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_data_keys_user_id_group_group_epoch",
                table: "data_keys",
                columns: new[] { "user_id", "group", "group_epoch" });

            migrationBuilder.CreateIndex(
                name: "IX_devices_pending_token_hash",
                table: "devices",
                column: "pending_token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_devices_token_hash",
                table: "devices",
                column: "token_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_key_wraps_user_id_credential_id",
                table: "key_wraps",
                columns: new[] { "user_id", "credential_id" });

            migrationBuilder.CreateIndex(
                name: "IX_key_wraps_user_id_group_group_epoch",
                table: "key_wraps",
                columns: new[] { "user_id", "group", "group_epoch" });

            migrationBuilder.CreateIndex(
                name: "IX_one_time_tokens_purpose",
                table: "one_time_tokens",
                column: "purpose",
                unique: true,
                filter: "purpose = 'Setup'");

            migrationBuilder.CreateIndex(
                name: "IX_one_time_tokens_user_id",
                table: "one_time_tokens",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_passkeys_credential_id",
                table: "passkeys",
                column: "credential_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_passkeys_user_id",
                table: "passkeys",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_pending_deletes_user_id_device_id",
                table: "pending_deletes",
                columns: new[] { "user_id", "device_id" });

            migrationBuilder.CreateIndex(
                name: "IX_pending_deletes_user_id_sample_uuid",
                table: "pending_deletes",
                columns: new[] { "user_id", "sample_uuid" });

            migrationBuilder.CreateIndex(
                name: "IX_samples_deleted_at",
                table: "samples",
                column: "deleted_at",
                filter: "deleted_at IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_samples_user_id_change_seq",
                table: "samples",
                columns: new[] { "user_id", "change_seq" });

            migrationBuilder.CreateIndex(
                name: "IX_samples_user_id_data_key_id_group",
                table: "samples",
                columns: new[] { "user_id", "data_key_id", "group" });

            migrationBuilder.CreateIndex(
                name: "IX_samples_user_id_type_end_us",
                table: "samples",
                columns: new[] { "user_id", "type", "end_us" });

            migrationBuilder.CreateIndex(
                name: "IX_samples_user_id_type_start_us",
                table: "samples",
                columns: new[] { "user_id", "type", "start_us" });

            migrationBuilder.CreateIndex(
                name: "IX_samples_user_id_uploaded_by_device_uploaded_at",
                table: "samples",
                columns: new[] { "user_id", "uploaded_by_device", "uploaded_at" });

            migrationBuilder.CreateIndex(
                name: "IX_samples_user_id_write_credential_id",
                table: "samples",
                columns: new[] { "user_id", "write_credential_id" });

            migrationBuilder.CreateIndex(
                name: "IX_upload_batches_user_id_device_id",
                table: "upload_batches",
                columns: new[] { "user_id", "device_id" });

            migrationBuilder.CreateIndex(
                name: "IX_write_queue_credential_id_idempotency_key",
                table: "write_queue",
                columns: new[] { "credential_id", "idempotency_key" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_write_queue_user_id_credential_id",
                table: "write_queue",
                columns: new[] { "user_id", "credential_id" });

            migrationBuilder.CreateIndex(
                name: "IX_write_queue_user_id_device_id_status",
                table: "write_queue",
                columns: new[] { "user_id", "device_id", "status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "key_wraps");

            migrationBuilder.DropTable(
                name: "one_time_tokens");

            migrationBuilder.DropTable(
                name: "passkeys");

            migrationBuilder.DropTable(
                name: "pending_deletes");

            migrationBuilder.DropTable(
                name: "upload_batches");

            migrationBuilder.DropTable(
                name: "write_queue");

            migrationBuilder.DropTable(
                name: "samples");

            migrationBuilder.DropTable(
                name: "api_credentials");

            migrationBuilder.DropTable(
                name: "data_keys");

            migrationBuilder.DropTable(
                name: "devices");

            migrationBuilder.DropTable(
                name: "group_keys");

            migrationBuilder.DropTable(
                name: "users");
        }
    }
}
