using Microsoft.EntityFrameworkCore.Migrations;
using NodaTime;

#nullable disable

namespace MediApp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddArchivedToAppointments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Instant>(
                name: "archived_at",
                table: "appointments",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "archived_at",
                table: "appointments");
        }
    }
}
