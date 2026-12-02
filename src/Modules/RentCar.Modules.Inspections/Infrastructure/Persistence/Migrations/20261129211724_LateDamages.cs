using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RentCar.Modules.Inspections.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LateDamages : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsLate",
                schema: "inspections",
                table: "damages",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsLate",
                schema: "inspections",
                table: "damage_cases",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsLate",
                schema: "inspections",
                table: "damages");

            migrationBuilder.DropColumn(
                name: "IsLate",
                schema: "inspections",
                table: "damage_cases");
        }
    }
}
