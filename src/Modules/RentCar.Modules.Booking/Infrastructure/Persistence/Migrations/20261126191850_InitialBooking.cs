using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RentCar.Modules.Bookings.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialBooking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "booking");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:btree_gist", ",,");

            migrationBuilder.CreateTable(
                name: "audit_log",
                schema: "booking",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    BookingId = table.Column<Guid>(type: "uuid", nullable: false),
                    PartnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    Action = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Kind = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Parameters = table.Column<string>(type: "jsonb", nullable: false),
                    UndoState = table.Column<string>(type: "jsonb", nullable: true),
                    SupportsUndo = table.Column<bool>(type: "boolean", nullable: false),
                    PerformedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    PerformedByRole = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    PerformedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Succeeded = table.Column<bool>(type: "boolean", nullable: false),
                    ErrorCode = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    IsUndone = table.Column<bool>(type: "boolean", nullable: false),
                    UndoneAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UndoneBy = table.Column<Guid>(type: "uuid", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_audit_log", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "bookings",
                schema: "booking",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: false),
                    PartnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    VehicleId = table.Column<Guid>(type: "uuid", nullable: false),
                    VehicleClass = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    PickupLocationId = table.Column<Guid>(type: "uuid", nullable: false),
                    ReturnLocationId = table.Column<Guid>(type: "uuid", nullable: false),
                    PickupAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ReturnAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    BufferMinutes = table.Column<int>(type: "integer", nullable: false),
                    BlockedUntil = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    HoldExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    PromoCode = table.Column<string>(type: "character varying(40)", maxLength: 40, nullable: true),
                    RebookedFromId = table.Column<Guid>(type: "uuid", nullable: true),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    TotalPrice = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    DepositAmount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    PaidAmount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    RefundedAmount = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    PaymentId = table.Column<Guid>(type: "uuid", nullable: true),
                    CancellationReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    RejectionReason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ConfirmedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ConfirmedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ClosedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ContractId = table.Column<Guid>(type: "uuid", nullable: true),
                    ContractNumber = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: true),
                    DepositHoldId = table.Column<Guid>(type: "uuid", nullable: true),
                    PickupInspectionId = table.Column<Guid>(type: "uuid", nullable: true),
                    ReturnInspectionId = table.Column<Guid>(type: "uuid", nullable: true),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    PickupMileage = table.Column<int>(type: "integer", nullable: true),
                    PickupFuelLevel = table.Column<int>(type: "integer", nullable: true),
                    ReturnedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReturnMileage = table.Column<int>(type: "integer", nullable: true),
                    ReturnFuelLevel = table.Column<int>(type: "integer", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    charges = table.Column<string>(type: "jsonb", nullable: true),
                    extras = table.Column<string>(type: "jsonb", nullable: true),
                    price_lines = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_bookings", x => x.Id);
                    table.CheckConstraint("ck_bookings_interval", "\"ReturnAt\" > \"PickupAt\" AND \"BlockedUntil\" >= \"ReturnAt\"");
                });

            migrationBuilder.CreateTable(
                name: "policies",
                schema: "booking",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    PartnerId = table.Column<Guid>(type: "uuid", nullable: false),
                    HoldMinutes = table.Column<int>(type: "integer", nullable: false),
                    BufferMinutes = table.Column<int>(type: "integer", nullable: false),
                    NoShowToleranceMinutes = table.Column<int>(type: "integer", nullable: false),
                    NoShowPenaltyPercent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    MinDriverAge = table.Column<int>(type: "integer", nullable: false),
                    MinLicenseYears = table.Column<int>(type: "integer", nullable: false),
                    PremiumMinDriverAge = table.Column<int>(type: "integer", nullable: false),
                    PremiumMinLicenseYears = table.Column<int>(type: "integer", nullable: false),
                    IncludedKmPerDay = table.Column<int>(type: "integer", nullable: false),
                    ExtraKmFee = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    FuelFeePerPercent = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    LateReturnGraceMinutes = table.Column<int>(type: "integer", nullable: false),
                    LateFeePerHour = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    CleaningFee = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    cancellation_tiers = table.Column<string>(type: "jsonb", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_policies", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_audit_log_BookingId_PerformedAt",
                schema: "booking",
                table: "audit_log",
                columns: new[] { "BookingId", "PerformedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_audit_log_PartnerId_PerformedAt",
                schema: "booking",
                table: "audit_log",
                columns: new[] { "PartnerId", "PerformedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_bookings_CustomerId",
                schema: "booking",
                table: "bookings",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_bookings_PartnerId_PickupAt",
                schema: "booking",
                table: "bookings",
                columns: new[] { "PartnerId", "PickupAt" });

            migrationBuilder.CreateIndex(
                name: "IX_bookings_Status_HoldExpiresAt",
                schema: "booking",
                table: "bookings",
                columns: new[] { "Status", "HoldExpiresAt" });

            migrationBuilder.CreateIndex(
                name: "IX_bookings_VehicleId_PickupAt",
                schema: "booking",
                table: "bookings",
                columns: new[] { "VehicleId", "PickupAt" });

            migrationBuilder.CreateIndex(
                name: "IX_policies_PartnerId",
                schema: "booking",
                table: "policies",
                column: "PartnerId",
                unique: true);

            // Hand-written (EF Core cannot model exclusion constraints): the same vehicle can never have two
            // blocking bookings whose [PickupAt, BlockedUntil) ranges overlap — even under concurrent requests.
            // BlockedUntil = ReturnAt + the company's preparation buffer (default 2 h).
            migrationBuilder.Sql("""
                ALTER TABLE booking.bookings
                ADD CONSTRAINT ex_bookings_vehicle_no_overlap
                EXCLUDE USING gist (
                    "VehicleId" WITH =,
                    tstzrange("PickupAt", "BlockedUntil", '[)') WITH &&
                )
                WHERE ("Status" IN ('Held', 'PendingConfirmation', 'Confirmed', 'Active'));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("ALTER TABLE booking.bookings DROP CONSTRAINT IF EXISTS ex_bookings_vehicle_no_overlap;");

            migrationBuilder.DropTable(
                name: "audit_log",
                schema: "booking");

            migrationBuilder.DropTable(
                name: "bookings",
                schema: "booking");

            migrationBuilder.DropTable(
                name: "policies",
                schema: "booking");
        }
    }
}
