using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TiendaOnline.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EspecificacionesDeProducto : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CaracteristicasCategoria",
                columns: table => new
                {
                    CaracteristicaCategoriaId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CategoriaId = table.Column<int>(type: "int", nullable: false),
                    Nombre = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Orden = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CaracteristicasCategoria", x => x.CaracteristicaCategoriaId);
                    table.ForeignKey(
                        name: "FK_CaracteristicasCategoria_Categorias_CategoriaId",
                        column: x => x.CategoriaId,
                        principalTable: "Categorias",
                        principalColumn: "CategoriaId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CaracteristicasProducto",
                columns: table => new
                {
                    CaracteristicaProductoId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProductoId = table.Column<int>(type: "int", nullable: false),
                    CaracteristicaCategoriaId = table.Column<int>(type: "int", nullable: false),
                    Valor = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CaracteristicasProducto", x => x.CaracteristicaProductoId);
                    table.ForeignKey(
                        name: "FK_CaracteristicasProducto_CaracteristicasCategoria_CaracteristicaCategoriaId",
                        column: x => x.CaracteristicaCategoriaId,
                        principalTable: "CaracteristicasCategoria",
                        principalColumn: "CaracteristicaCategoriaId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CaracteristicasProducto_Productos_ProductoId",
                        column: x => x.ProductoId,
                        principalTable: "Productos",
                        principalColumn: "ProductoId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CaracteristicasCategoria_CategoriaId_Nombre",
                table: "CaracteristicasCategoria",
                columns: new[] { "CategoriaId", "Nombre" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CaracteristicasProducto_CaracteristicaCategoriaId",
                table: "CaracteristicasProducto",
                column: "CaracteristicaCategoriaId");

            migrationBuilder.CreateIndex(
                name: "IX_CaracteristicasProducto_ProductoId_CaracteristicaCategoriaId",
                table: "CaracteristicasProducto",
                columns: new[] { "ProductoId", "CaracteristicaCategoriaId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CaracteristicasProducto");

            migrationBuilder.DropTable(
                name: "CaracteristicasCategoria");
        }
    }
}
