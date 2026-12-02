using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RentCar.Modules.Inspections.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DamageEstimateBreakdown : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "EstimatedLaborCost",
                schema: "inspections",
                table: "damage_cases",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "EstimatedPartsCost",
                schema: "inspections",
                table: "damage_cases",
                type: "numeric(12,2)",
                precision: 12,
                scale: 2,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "EstimatedLaborCost",
                schema: "inspections",
                table: "damage_cases");

            migrationBuilder.DropColumn(
                name: "EstimatedPartsCost",
                schema: "inspections",
                table: "damage_cases");
        }
    }
}
