using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RentCar.Modules.Contracts.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OtpRequestRateLimitIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_otp_challenges_ContractId_IssuedAt",
                schema: "contracts",
                table: "otp_challenges",
                columns: new[] { "ContractId", "IssuedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_otp_challenges_ContractId_IssuedAt",
                schema: "contracts",
                table: "otp_challenges");
        }
    }
}
