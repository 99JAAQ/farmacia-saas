using System;
using Farmacia.Infrastructure.Persistence.Tenancy;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Farmacia.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCounterSales : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "DeviceId",
                table: "Sales",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ReceivedAt",
                table: "Sales",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "SaleDiscrepancies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SaleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Type = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Description = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Expected = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Actual = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    DetectedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ReviewedBy = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReviewedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ReviewNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    PharmacyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SaleDiscrepancies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SaleDiscrepancies_AspNetUsers_ReviewedBy",
                        column: x => x.ReviewedBy,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SaleDiscrepancies_Pharmacies_PharmacyId",
                        column: x => x.PharmacyId,
                        principalTable: "Pharmacies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SaleDiscrepancies_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SaleDiscrepancies_Sales_SaleId",
                        column: x => x.SaleId,
                        principalTable: "Sales",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "TicketNumberBlocks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    First = table.Column<long>(type: "bigint", nullable: false),
                    Last = table.Column<long>(type: "bigint", nullable: false),
                    IssuedTo = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    IssuedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PharmacyId = table.Column<Guid>(type: "uniqueidentifier", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TicketNumberBlocks", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TicketNumberBlocks_AspNetUsers_IssuedTo",
                        column: x => x.IssuedTo,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TicketNumberBlocks_Pharmacies_PharmacyId",
                        column: x => x.PharmacyId,
                        principalTable: "Pharmacies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SaleDiscrepancies_PharmacyId_ReviewedAt_DetectedAt",
                table: "SaleDiscrepancies",
                columns: new[] { "PharmacyId", "ReviewedAt", "DetectedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SaleDiscrepancies_ProductId",
                table: "SaleDiscrepancies",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_SaleDiscrepancies_ReviewedBy",
                table: "SaleDiscrepancies",
                column: "ReviewedBy");

            migrationBuilder.CreateIndex(
                name: "IX_SaleDiscrepancies_SaleId",
                table: "SaleDiscrepancies",
                column: "SaleId");

            migrationBuilder.CreateIndex(
                name: "IX_TicketNumberBlocks_IssuedTo",
                table: "TicketNumberBlocks",
                column: "IssuedTo");

            migrationBuilder.CreateIndex(
                name: "IX_TicketNumberBlocks_PharmacyId_DeviceId_First",
                table: "TicketNumberBlocks",
                columns: new[] { "PharmacyId", "DeviceId", "First" });

            // Written by hand: every tenant table joins the Row-Level Security policy (ADR 0014; RowLevelSecurityTests).
            migrationBuilder.AddTenantIsolation("SaleDiscrepancies");
            migrationBuilder.AddTenantIsolation("TicketNumberBlocks");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // A table in a schema-bound policy cannot be dropped before leaving it.
            migrationBuilder.RemoveTenantIsolation("SaleDiscrepancies");
            migrationBuilder.RemoveTenantIsolation("TicketNumberBlocks");

            migrationBuilder.DropTable(
                name: "SaleDiscrepancies");

            migrationBuilder.DropTable(
                name: "TicketNumberBlocks");

            migrationBuilder.DropColumn(
                name: "DeviceId",
                table: "Sales");

            migrationBuilder.DropColumn(
                name: "ReceivedAt",
                table: "Sales");
        }
    }
}
