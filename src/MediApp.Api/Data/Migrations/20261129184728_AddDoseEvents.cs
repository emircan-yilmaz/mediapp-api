using System;
using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;

#nullable disable

namespace MediApp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddDoseEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "dose_events",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    profile_id = table.Column<Guid>(type: "uuid", nullable: false),
                    medication_id = table.Column<Guid>(type: "uuid", nullable: false),
                    schedule_id = table.Column<Guid>(type: "uuid", nullable: true),
                    scheduled_for = table.Column<Instant>(type: "timestamp with time zone", nullable: true),
                    action = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    occurred_at = table.Column<Instant>(type: "timestamp with time zone", nullable: false),
                    previous_event_id = table.Column<Guid>(type: "uuid", nullable: true),
                    recorded_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    source = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    created_at = table.Column<Instant>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_dose_events", x => x.id);
                    table.CheckConstraint("ck_dose_events_action", "action IN ('taken', 'skipped', 'undone')");
                    table.CheckConstraint("ck_dose_events_planned_dose_has_schedule", "scheduled_for IS NULL OR schedule_id IS NOT NULL");
                    table.CheckConstraint("ck_dose_events_source", "source IN ('app', 'notification', 'widget')");
                    table.ForeignKey(
                        name: "fk_dose_events_dose_events_previous_event_id",
                        column: x => x.previous_event_id,
                        principalTable: "dose_events",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_dose_events_medications_medication_id",
                        column: x => x.medication_id,
                        principalTable: "medications",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_dose_events_profiles_profile_id",
                        column: x => x.profile_id,
                        principalTable: "profiles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_dose_events_schedules_schedule_id",
                        column: x => x.schedule_id,
                        principalTable: "schedules",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_dose_events_users_recorded_by_user_id",
                        column: x => x.recorded_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "ix_dose_events_medication_id",
                table: "dose_events",
                column: "medication_id");

            migrationBuilder.CreateIndex(
                name: "ix_dose_events_previous_event_id",
                table: "dose_events",
                column: "previous_event_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_dose_events_profile_id_occurred_at",
                table: "dose_events",
                columns: new[] { "profile_id", "occurred_at" });

            migrationBuilder.CreateIndex(
                name: "ix_dose_events_recorded_by_user_id",
                table: "dose_events",
                column: "recorded_by_user_id");

            migrationBuilder.CreateIndex(
                name: "ix_dose_events_schedule_id_scheduled_for",
                table: "dose_events",
                columns: new[] { "schedule_id", "scheduled_for" });

            migrationBuilder.CreateIndex(
                name: "ux_dose_events_first_mark",
                table: "dose_events",
                columns: new[] { "schedule_id", "scheduled_for" },
                unique: true,
                filter: "previous_event_id IS NULL AND scheduled_for IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "dose_events");
        }
    }
}
