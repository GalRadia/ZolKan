using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ZolKan.Api.Migrations
{
    /// <inheritdoc />
    public partial class ClubPrices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "club_only",
                table: "promotions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "club_name",
                table: "chains",
                type: "text",
                nullable: true);

            // Today's files were read without club deals, so let the next import read them again.
            migrationBuilder.Sql("update stores set promos_as_of = null");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "club_only",
                table: "promotions");

            migrationBuilder.DropColumn(
                name: "club_name",
                table: "chains");
        }
    }
}
