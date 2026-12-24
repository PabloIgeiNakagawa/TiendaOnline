using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Tesoreria.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TarjetasRegalo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "MontoConTarjetaRegalo",
                table: "PagosRegistrados",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "TarjetasRegaloContabilizadas",
                columns: table => new
                {
                    TarjetaRegaloContabilizadaId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EventoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Tipo = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CompraTarjetaRegaloId = table.Column<int>(type: "int", nullable: true),
                    TarjetaRegaloId = table.Column<int>(type: "int", nullable: true),
                    Monto = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Fecha = table.Column<DateTime>(type: "datetime2", nullable: false),
                    AsientoId = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TarjetasRegaloContabilizadas", x => x.TarjetaRegaloContabilizadaId);
                    table.ForeignKey(
                        name: "FK_TarjetasRegaloContabilizadas_Asientos_AsientoId",
                        column: x => x.AsientoId,
                        principalTable: "Asientos",
                        principalColumn: "AsientoId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TarjetasRegaloContabilizadas_AsientoId",
                table: "TarjetasRegaloContabilizadas",
                column: "AsientoId");

            migrationBuilder.CreateIndex(
                name: "IX_TarjetasRegaloContabilizadas_EventoId",
                table: "TarjetasRegaloContabilizadas",
                column: "EventoId");

            migrationBuilder.CreateIndex(
                name: "IX_TarjetasRegaloContabilizadas_Tipo_CompraTarjetaRegaloId",
                table: "TarjetasRegaloContabilizadas",
                columns: new[] { "Tipo", "CompraTarjetaRegaloId" },
                unique: true,
                filter: "[CompraTarjetaRegaloId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_TarjetasRegaloContabilizadas_Tipo_TarjetaRegaloId",
                table: "TarjetasRegaloContabilizadas",
                columns: new[] { "Tipo", "TarjetaRegaloId" },
                unique: true,
                filter: "[TarjetaRegaloId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TarjetasRegaloContabilizadas");

            migrationBuilder.DropColumn(
                name: "MontoConTarjetaRegalo",
                table: "PagosRegistrados");
        }
    }
}
