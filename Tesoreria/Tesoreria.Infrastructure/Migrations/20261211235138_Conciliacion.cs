using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tesoreria.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class Conciliacion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ImportacionesConciliacion",
                columns: table => new
                {
                    ImportacionConciliacionId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    HashArchivo = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Formato = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    NombreArchivo = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ImportadoEn = table.Column<DateTime>(type: "datetime2", nullable: false),
                    FilasLeidas = table.Column<int>(type: "int", nullable: false),
                    FilasImportadas = table.Column<int>(type: "int", nullable: false),
                    FilasDuplicadas = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ImportacionesConciliacion", x => x.ImportacionConciliacionId);
                });

            migrationBuilder.CreateTable(
                name: "MovimientosExternos",
                columns: table => new
                {
                    MovimientoExternoId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ImportacionConciliacionId = table.Column<int>(type: "int", nullable: true),
                    Origen = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Fecha = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Monto = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    ReferenciaExterna = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Descripcion = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Estado = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    PagoRegistradoId = table.Column<int>(type: "int", nullable: true),
                    MontoEsperado = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    Diferencia = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    CuentaSugerida = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MovimientosExternos", x => x.MovimientoExternoId);
                    table.ForeignKey(
                        name: "FK_MovimientosExternos_ImportacionesConciliacion_ImportacionConciliacionId",
                        column: x => x.ImportacionConciliacionId,
                        principalTable: "ImportacionesConciliacion",
                        principalColumn: "ImportacionConciliacionId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MovimientosExternos_PagosRegistrados_PagoRegistradoId",
                        column: x => x.PagoRegistradoId,
                        principalTable: "PagosRegistrados",
                        principalColumn: "PagoRegistradoId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ImportacionesConciliacion_HashArchivo",
                table: "ImportacionesConciliacion",
                column: "HashArchivo",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ImportacionesConciliacion_ImportadoEn",
                table: "ImportacionesConciliacion",
                column: "ImportadoEn");

            migrationBuilder.CreateIndex(
                name: "IX_MovimientosExternos_Estado",
                table: "MovimientosExternos",
                column: "Estado");

            migrationBuilder.CreateIndex(
                name: "IX_MovimientosExternos_ImportacionConciliacionId",
                table: "MovimientosExternos",
                column: "ImportacionConciliacionId");

            migrationBuilder.CreateIndex(
                name: "IX_MovimientosExternos_Origen_ReferenciaExterna",
                table: "MovimientosExternos",
                columns: new[] { "Origen", "ReferenciaExterna" },
                unique: true,
                filter: "[ReferenciaExterna] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MovimientosExternos_PagoRegistradoId",
                table: "MovimientosExternos",
                column: "PagoRegistradoId",
                unique: true,
                filter: "[PagoRegistradoId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MovimientosExternos");

            migrationBuilder.DropTable(
                name: "ImportacionesConciliacion");
        }
    }
}
