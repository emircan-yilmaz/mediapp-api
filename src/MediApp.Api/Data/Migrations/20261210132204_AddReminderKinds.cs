using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MediApp.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddReminderKinds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "reminder_minutes",
                table: "appointments");

            migrationBuilder.AddColumn<string>(
                name: "reminders",
                table: "appointments",
                type: "jsonb",
                nullable: false,
                defaultValue: "[]");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "reminders",
                table: "appointments");

            migrationBuilder.AddColumn<List<int>>(
                name: "reminder_minutes",
                table: "appointments",
                type: "integer[]",
                nullable: false,
                defaultValue: new List<int>());
        }
    }
}
