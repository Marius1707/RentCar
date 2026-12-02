using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RentCar.Modules.Payments.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LateDamageInvoices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_invoices_BookingId_Type",
                schema: "payments",
                table: "invoices");

            migrationBuilder.AddColumn<string>(
                name: "SourceReference",
                schema: "payments",
                table: "invoices",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_invoices_BookingId_Type",
                schema: "payments",
                table: "invoices",
                columns: new[] { "BookingId", "Type" },
                unique: true,
                filter: "\"BookingId\" IS NOT NULL AND \"Type\" <> 'LateDamage'");

            migrationBuilder.CreateIndex(
                name: "IX_invoices_SourceReference",
                schema: "payments",
                table: "invoices",
                column: "SourceReference",
                unique: true,
                filter: "\"SourceReference\" IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_invoices_BookingId_Type",
                schema: "payments",
                table: "invoices");

            migrationBuilder.DropIndex(
                name: "IX_invoices_SourceReference",
                schema: "payments",
                table: "invoices");

            migrationBuilder.DropColumn(
                name: "SourceReference",
                schema: "payments",
                table: "invoices");

            migrationBuilder.CreateIndex(
                name: "IX_invoices_BookingId_Type",
                schema: "payments",
                table: "invoices",
                columns: new[] { "BookingId", "Type" },
                unique: true,
                filter: "\"BookingId\" IS NOT NULL");
        }
    }
}
