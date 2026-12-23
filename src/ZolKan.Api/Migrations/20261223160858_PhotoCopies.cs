using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ZolKan.Api.Migrations
{
    /// <inheritdoc />
    public partial class PhotoCopies : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "product_photos",
                columns: table => new
                {
                    barcode = table.Column<string>(type: "text", nullable: false),
                    source_url = table.Column<string>(type: "text", nullable: false),
                    jpeg = table.Column<byte[]>(type: "bytea", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_product_photos", x => x.barcode);
                    table.ForeignKey(
                        name: "FK_product_photos_products_barcode",
                        column: x => x.barcode,
                        principalTable: "products",
                        principalColumn: "barcode",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "product_photos");
        }
    }
}
