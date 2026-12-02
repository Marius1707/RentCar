using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RentCar.Modules.Contracts.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DocumentSignatures : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "ContractId",
                schema: "contracts",
                table: "otp_challenges",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "DocumentId",
                schema: "contracts",
                table: "otp_challenges",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DocumentType",
                schema: "contracts",
                table: "otp_challenges",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "document_signatures",
                schema: "contracts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    DocumentType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    DocumentId = table.Column<Guid>(type: "uuid", nullable: false),
                    Method = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    SignerName = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    SignerUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    RecordedBy = table.Column<Guid>(type: "uuid", nullable: true),
                    ContentHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    SignedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IpAddress = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    UserAgent = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    OtpChallengeId = table.Column<Guid>(type: "uuid", nullable: true),
                    ImageKey = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    ImageSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_document_signatures", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_otp_challenges_DocumentType_DocumentId_IssuedAt",
                schema: "contracts",
                table: "otp_challenges",
                columns: new[] { "DocumentType", "DocumentId", "IssuedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_document_signatures_DocumentType_DocumentId_ContentHash_Met~",
                schema: "contracts",
                table: "document_signatures",
                columns: new[] { "DocumentType", "DocumentId", "ContentHash", "Method" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "document_signatures",
                schema: "contracts");

            migrationBuilder.DropIndex(
                name: "IX_otp_challenges_DocumentType_DocumentId_IssuedAt",
                schema: "contracts",
                table: "otp_challenges");

            migrationBuilder.DropColumn(
                name: "DocumentId",
                schema: "contracts",
                table: "otp_challenges");

            migrationBuilder.DropColumn(
                name: "DocumentType",
                schema: "contracts",
                table: "otp_challenges");

            migrationBuilder.AlterColumn<Guid>(
                name: "ContractId",
                schema: "contracts",
                table: "otp_challenges",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
