using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DigiByte.Pay.Api.Migrations
{
    /// <inheritdoc />
    public partial class AddStorefront : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "PayPageEnabled",
                table: "Stores",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ShopperNote",
                table: "Sessions",
                type: "character varying(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Sessions_StoreId_Source_Status_ExpiresAt",
                table: "Sessions",
                columns: new[] { "StoreId", "Source", "Status", "ExpiresAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Sessions_StoreId_Source_Status_ExpiresAt",
                table: "Sessions");

            migrationBuilder.DropColumn(
                name: "PayPageEnabled",
                table: "Stores");

            migrationBuilder.DropColumn(
                name: "ShopperNote",
                table: "Sessions");
        }
    }
}
