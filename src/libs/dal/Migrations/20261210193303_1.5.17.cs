using TNO.DAL;
using System;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace TNO.DAL.Migrations
{
    /// <inheritdoc />
    public partial class _1517 : SeedMigration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            PreUp(migrationBuilder);
            migrationBuilder.AlterColumn<string>(
                name: "value",
                table: "setting",
                type: "text",
                nullable: false,
                defaultValueSql: "''",
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldDefaultValueSql: "''");

            migrationBuilder.AlterColumn<long>(
                name: "content_id",
                table: "notification_instance",
                type: "bigint",
                nullable: true,
                oldClrType: typeof(long),
                oldType: "bigint");

            migrationBuilder.AddColumn<long>(
                name: "live_keyword_alert_id",
                table: "notification_instance",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "live_keyword_group",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    owner_id = table.Column<int>(type: "integer", nullable: false),
                    keywords = table.Column<string[]>(type: "text[]", nullable: false),
                    color = table.Column<string>(type: "character varying(7)", maxLength: 7, nullable: false, defaultValue: "#fcba19"),
                    notification_id = table.Column<int>(type: "integer", nullable: false),
                    created_by = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    created_on = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    updated_on = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    version = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "0"),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false, defaultValueSql: "''"),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_live_keyword_group", x => x.id);
                    table.ForeignKey(
                        name: "FK_live_keyword_group_notification_notification_id",
                        column: x => x.notification_id,
                        principalTable: "notification",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_live_keyword_group_user_owner_id",
                        column: x => x.owner_id,
                        principalTable: "user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "live_source",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ingest_key_hash = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    language = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false, defaultValue: "en-CA"),
                    last_audio_on = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    settings = table.Column<JsonDocument>(type: "jsonb", nullable: false, defaultValueSql: "'{}'::jsonb"),
                    created_by = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    created_on = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    updated_on = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    version = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "0"),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false, defaultValueSql: "''"),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_live_source", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "live_event",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    live_source_id = table.Column<int>(type: "integer", nullable: false),
                    status = table.Column<int>(type: "integer", nullable: false),
                    scheduled_start_on = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    scheduled_end_on = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    started_on = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ended_on = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    end_reason = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false, defaultValue: ""),
                    source_id = table.Column<int>(type: "integer", nullable: true),
                    media_type_id = table.Column<int>(type: "integer", nullable: true),
                    license_id = table.Column<int>(type: "integer", nullable: true),
                    save_as_content = table.Column<bool>(type: "boolean", nullable: false),
                    content_id = table.Column<long>(type: "bigint", nullable: true),
                    replay_until = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    settings = table.Column<JsonDocument>(type: "jsonb", nullable: false, defaultValueSql: "'{}'::jsonb"),
                    created_by = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    created_on = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    updated_on = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    version = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "0"),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    description = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false, defaultValueSql: "''"),
                    is_enabled = table.Column<bool>(type: "boolean", nullable: false),
                    sort_order = table.Column<int>(type: "integer", nullable: false, defaultValue: 0)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_live_event", x => x.id);
                    table.ForeignKey(
                        name: "FK_live_event_content_content_id",
                        column: x => x.content_id,
                        principalTable: "content",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_live_event_license_license_id",
                        column: x => x.license_id,
                        principalTable: "license",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_live_event_live_source_live_source_id",
                        column: x => x.live_source_id,
                        principalTable: "live_source",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_live_event_media_type_media_type_id",
                        column: x => x.media_type_id,
                        principalTable: "media_type",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_live_event_source_source_id",
                        column: x => x.source_id,
                        principalTable: "source",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "live_transcript",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    live_event_id = table.Column<int>(type: "integer", nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    started_on = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    offset_ms = table.Column<long>(type: "bigint", nullable: false),
                    duration_ms = table.Column<long>(type: "bigint", nullable: false),
                    text = table.Column<string>(type: "text", nullable: false),
                    confidence = table.Column<float>(type: "real", nullable: true),
                    created_by = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    created_on = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    updated_on = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    version = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "0")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_live_transcript", x => x.id);
                    table.ForeignKey(
                        name: "FK_live_transcript_live_event_live_event_id",
                        column: x => x.live_event_id,
                        principalTable: "live_event",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "live_keyword_alert",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    live_keyword_group_id = table.Column<int>(type: "integer", nullable: false),
                    live_event_id = table.Column<int>(type: "integer", nullable: false),
                    live_transcript_id = table.Column<long>(type: "bigint", nullable: false),
                    keyword = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    excerpt = table.Column<string>(type: "text", nullable: false),
                    created_by = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    created_on = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    updated_by = table.Column<string>(type: "character varying(250)", maxLength: 250, nullable: false),
                    updated_on = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                    version = table.Column<long>(type: "bigint", nullable: false, defaultValueSql: "0")
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_live_keyword_alert", x => x.id);
                    table.ForeignKey(
                        name: "FK_live_keyword_alert_live_event_live_event_id",
                        column: x => x.live_event_id,
                        principalTable: "live_event",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_live_keyword_alert_live_keyword_group_live_keyword_group_id",
                        column: x => x.live_keyword_group_id,
                        principalTable: "live_keyword_group",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_live_keyword_alert_live_transcript_live_transcript_id",
                        column: x => x.live_transcript_id,
                        principalTable: "live_transcript",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_notification_instance_live_keyword_alert_id",
                table: "notification_instance",
                column: "live_keyword_alert_id");

            migrationBuilder.AddCheckConstraint(
                name: "CK_notification_instance_subject",
                table: "notification_instance",
                sql: "(content_id IS NOT NULL) <> (live_keyword_alert_id IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_live_event_content_id",
                table: "live_event",
                column: "content_id");

            migrationBuilder.CreateIndex(
                name: "IX_live_event_license_id",
                table: "live_event",
                column: "license_id");

            migrationBuilder.CreateIndex(
                name: "IX_live_event_live_source_id_live",
                table: "live_event",
                column: "live_source_id",
                unique: true,
                filter: "status = 1");

            migrationBuilder.CreateIndex(
                name: "IX_live_event_media_type_id",
                table: "live_event",
                column: "media_type_id");

            migrationBuilder.CreateIndex(
                name: "IX_live_event_source_id",
                table: "live_event",
                column: "source_id");

            migrationBuilder.CreateIndex(
                name: "IX_live_event_status_scheduled_start_on",
                table: "live_event",
                columns: new[] { "status", "scheduled_start_on" });

            migrationBuilder.CreateIndex(
                name: "IX_liveevent_is_enabled",
                table: "live_event",
                columns: new[] { "is_enabled", "name" });

            migrationBuilder.CreateIndex(
                name: "IX_live_keyword_alert_live_event_id",
                table: "live_keyword_alert",
                column: "live_event_id");

            migrationBuilder.CreateIndex(
                name: "IX_live_keyword_alert_live_keyword_group_id_live_event_id",
                table: "live_keyword_alert",
                columns: new[] { "live_keyword_group_id", "live_event_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_live_keyword_alert_live_transcript_id",
                table: "live_keyword_alert",
                column: "live_transcript_id");

            migrationBuilder.CreateIndex(
                name: "IX_live_keyword_group_notification_id",
                table: "live_keyword_group",
                column: "notification_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_live_keyword_group_owner_id_name",
                table: "live_keyword_group",
                columns: new[] { "owner_id", "name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_livekeywordgroup_is_enabled",
                table: "live_keyword_group",
                columns: new[] { "is_enabled", "name" });

            migrationBuilder.CreateIndex(
                name: "IX_live_source_ingest_key_hash",
                table: "live_source",
                column: "ingest_key_hash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_live_source_name",
                table: "live_source",
                column: "name",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_livesource_is_enabled",
                table: "live_source",
                columns: new[] { "is_enabled", "name" });

            migrationBuilder.CreateIndex(
                name: "IX_live_transcript_live_event_id_sequence",
                table: "live_transcript",
                columns: new[] { "live_event_id", "sequence" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_notification_instance_live_keyword_alert_live_keyword_alert~",
                table: "notification_instance",
                column: "live_keyword_alert_id",
                principalTable: "live_keyword_alert",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
            PostUp(migrationBuilder);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            PreDown(migrationBuilder);
            migrationBuilder.DropForeignKey(
                name: "FK_notification_instance_live_keyword_alert_live_keyword_alert~",
                table: "notification_instance");

            migrationBuilder.DropTable(
                name: "live_keyword_alert");

            migrationBuilder.DropTable(
                name: "live_keyword_group");

            migrationBuilder.DropTable(
                name: "live_transcript");

            migrationBuilder.DropTable(
                name: "live_event");

            migrationBuilder.DropTable(
                name: "live_source");

            migrationBuilder.DropIndex(
                name: "IX_notification_instance_live_keyword_alert_id",
                table: "notification_instance");

            migrationBuilder.DropCheckConstraint(
                name: "CK_notification_instance_subject",
                table: "notification_instance");

            migrationBuilder.DropColumn(
                name: "live_keyword_alert_id",
                table: "notification_instance");

            migrationBuilder.AlterColumn<string>(
                name: "value",
                table: "setting",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                defaultValueSql: "''",
                oldClrType: typeof(string),
                oldType: "text",
                oldDefaultValueSql: "''");

            migrationBuilder.AlterColumn<long>(
                name: "content_id",
                table: "notification_instance",
                type: "bigint",
                nullable: false,
                defaultValue: 0L,
                oldClrType: typeof(long),
                oldType: "bigint",
                oldNullable: true);
            PostDown(migrationBuilder);
        }
    }
}
