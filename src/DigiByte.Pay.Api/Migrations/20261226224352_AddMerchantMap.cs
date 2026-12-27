using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DigiByte.Pay.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddMerchantMap : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MapListings",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    StoreId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    MerchantId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Description = table.Column<string>(type: "character varying(280)", maxLength: 280, nullable: true),
                    Website = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Phone = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    Hours = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    TimeZone = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: true),
                    Country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    Address = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Lat = table.Column<double>(type: "double precision", nullable: true),
                    Lon = table.Column<double>(type: "double precision", nullable: true),
                    Approximate = table.Column<bool>(type: "boolean", nullable: false),
                    PublicAddress = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    PublicLat = table.Column<double>(type: "double precision", nullable: true),
                    PublicLon = table.Column<double>(type: "double precision", nullable: true),
                    ShowRecentlyPaid = table.Column<bool>(type: "boolean", nullable: false),
                    RecentlyPaid = table.Column<bool>(type: "boolean", nullable: false),
                    PublishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ConfirmedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    LapsedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    HiddenAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    HiddenReason = table.Column<string>(type: "character varying(280)", maxLength: 280, nullable: true),
                    ReviewRequestedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReviewedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ReplacesPlaceId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Version = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MapListings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MapListings_Stores_StoreId",
                        column: x => x.StoreId,
                        principalTable: "Stores",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MapOperatorActions",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    OperatorMerchantId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Action = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    TargetId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    TargetMerchantId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: true),
                    Reason = table.Column<string>(type: "character varying(280)", maxLength: 280, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MapOperatorActions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MapPlaces",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Name = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    Category = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Website = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    Country = table.Column<string>(type: "character varying(2)", maxLength: 2, nullable: false),
                    Address = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Town = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    TownLat = table.Column<double>(type: "double precision", nullable: false),
                    TownLon = table.Column<double>(type: "double precision", nullable: false),
                    Lat = table.Column<double>(type: "double precision", nullable: true),
                    Lon = table.Column<double>(type: "double precision", nullable: true),
                    AcceptsDgb = table.Column<bool>(type: "boolean", nullable: false),
                    AcceptsDd = table.Column<bool>(type: "boolean", nullable: false),
                    ProofUrl = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CheckedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    RejectedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    Version = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MapPlaces", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MapReports",
                columns: table => new
                {
                    Id = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    TargetId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Reason = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Count = table.Column<int>(type: "integer", nullable: false),
                    Notes = table.Column<string>(type: "character varying(9000)", maxLength: 9000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    LastReportedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ResolvedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MapReports", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MapSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false),
                    IsOpen = table.Column<bool>(type: "boolean", nullable: false),
                    ChangedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MapSettings", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MapListings_MerchantId",
                table: "MapListings",
                column: "MerchantId");

            migrationBuilder.CreateIndex(
                name: "IX_MapListings_PublishedAt",
                table: "MapListings",
                column: "PublishedAt");

            migrationBuilder.CreateIndex(
                name: "IX_MapListings_ReviewedAt",
                table: "MapListings",
                column: "ReviewedAt");

            migrationBuilder.CreateIndex(
                name: "IX_MapListings_StoreId",
                table: "MapListings",
                column: "StoreId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MapOperatorActions_TargetId",
                table: "MapOperatorActions",
                column: "TargetId");

            migrationBuilder.CreateIndex(
                name: "IX_MapOperatorActions_TargetMerchantId",
                table: "MapOperatorActions",
                column: "TargetMerchantId");

            migrationBuilder.CreateIndex(
                name: "IX_MapPlaces_Status",
                table: "MapPlaces",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_MapReports_ResolvedAt",
                table: "MapReports",
                column: "ResolvedAt");

            migrationBuilder.CreateIndex(
                name: "IX_MapReports_TargetId",
                table: "MapReports",
                column: "TargetId");

            migrationBuilder.CreateIndex(
                name: "IX_MapReports_TargetId_Reason",
                table: "MapReports",
                columns: new[] { "TargetId", "Reason" },
                unique: true,
                filter: "\"ResolvedAt\" IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MapListings");

            migrationBuilder.DropTable(
                name: "MapOperatorActions");

            migrationBuilder.DropTable(
                name: "MapPlaces");

            migrationBuilder.DropTable(
                name: "MapReports");

            migrationBuilder.DropTable(
                name: "MapSettings");
        }
    }
}
