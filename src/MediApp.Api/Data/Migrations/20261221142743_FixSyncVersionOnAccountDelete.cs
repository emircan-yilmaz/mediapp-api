using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MediApp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class FixSyncVersionOnAccountDelete : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // On account delete the profile is gone by the time its dose events lose recorded_by_user_id.
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION set_sync_version() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    UPDATE profiles SET sync_version = sync_version + 1 WHERE id = NEW.profile_id
                    RETURNING sync_version INTO NEW.sync_version;
                    IF NOT FOUND THEN
                        NEW.sync_version := OLD.sync_version;
                    END IF;
                    RETURN NEW;
                END
                $$;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                CREATE OR REPLACE FUNCTION set_sync_version() RETURNS trigger LANGUAGE plpgsql AS $$
                BEGIN
                    UPDATE profiles SET sync_version = sync_version + 1 WHERE id = NEW.profile_id
                    RETURNING sync_version INTO NEW.sync_version;
                    RETURN NEW;
                END
                $$;
                """);
        }
    }
}
