using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MediApp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddSyncVersions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_medications_profile_id",
                table: "medications");

            migrationBuilder.AddColumn<long>(
                name: "sync_version",
                table: "schedules",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "sync_version",
                table: "profiles",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "sync_version",
                table: "medications",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "sync_version",
                table: "dose_events",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<long>(
                name: "sync_version",
                table: "appointments",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.CreateIndex(
                name: "ix_medications_profile_id_sync_version",
                table: "medications",
                columns: new[] { "profile_id", "sync_version" });

            migrationBuilder.CreateIndex(
                name: "ix_dose_events_profile_id_sync_version",
                table: "dose_events",
                columns: new[] { "profile_id", "sync_version" });

            migrationBuilder.CreateIndex(
                name: "ix_appointments_profile_id_sync_version",
                table: "appointments",
                columns: new[] { "profile_id", "sync_version" });

            // The profile row stays locked until commit, so numbers commit in order; the updates at the end number old rows.
            migrationBuilder.Sql("""
                CREATE FUNCTION set_sync_version() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    UPDATE profiles SET sync_version = sync_version + 1 WHERE id = NEW.profile_id
                    RETURNING sync_version INTO NEW.sync_version;
                    RETURN NEW;
                END
                $$;

                CREATE FUNCTION set_schedule_sync_version() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    UPDATE profiles SET sync_version = sync_version + 1
                    WHERE id = (SELECT profile_id FROM medications WHERE id = NEW.medication_id)
                    RETURNING sync_version INTO NEW.sync_version;
                    RETURN NEW;
                END
                $$;

                CREATE TRIGGER set_sync_version BEFORE INSERT OR UPDATE ON medications
                    FOR EACH ROW EXECUTE FUNCTION set_sync_version();
                CREATE TRIGGER set_sync_version BEFORE INSERT OR UPDATE ON schedules
                    FOR EACH ROW EXECUTE FUNCTION set_schedule_sync_version();
                CREATE TRIGGER set_sync_version BEFORE INSERT OR UPDATE ON dose_events
                    FOR EACH ROW EXECUTE FUNCTION set_sync_version();
                CREATE TRIGGER set_sync_version BEFORE INSERT OR UPDATE ON appointments
                    FOR EACH ROW EXECUTE FUNCTION set_sync_version();

                UPDATE medications SET sync_version = 0;
                UPDATE schedules SET sync_version = 0;
                UPDATE appointments SET sync_version = 0;
                UPDATE dose_events SET sync_version = 0;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DROP TRIGGER set_sync_version ON appointments;
                DROP TRIGGER set_sync_version ON dose_events;
                DROP TRIGGER set_sync_version ON schedules;
                DROP TRIGGER set_sync_version ON medications;
                DROP FUNCTION set_schedule_sync_version();
                DROP FUNCTION set_sync_version();
                """);

            migrationBuilder.DropIndex(
                name: "ix_medications_profile_id_sync_version",
                table: "medications");

            migrationBuilder.DropIndex(
                name: "ix_dose_events_profile_id_sync_version",
                table: "dose_events");

            migrationBuilder.DropIndex(
                name: "ix_appointments_profile_id_sync_version",
                table: "appointments");

            migrationBuilder.DropColumn(
                name: "sync_version",
                table: "schedules");

            migrationBuilder.DropColumn(
                name: "sync_version",
                table: "profiles");

            migrationBuilder.DropColumn(
                name: "sync_version",
                table: "medications");

            migrationBuilder.DropColumn(
                name: "sync_version",
                table: "dose_events");

            migrationBuilder.DropColumn(
                name: "sync_version",
                table: "appointments");

            migrationBuilder.CreateIndex(
                name: "ix_medications_profile_id",
                table: "medications",
                column: "profile_id");
        }
    }
}
