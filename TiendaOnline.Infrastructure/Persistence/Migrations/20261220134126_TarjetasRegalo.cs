using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TiendaOnline.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class TarjetasRegalo : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "MontoConTarjetaRegalo",
                table: "Pedidos",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "TarjetaRegaloId",
                table: "Pedidos",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "ComprasTarjetaRegalo",
                columns: table => new
                {
                    CompraTarjetaRegaloId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UsuarioId = table.Column<int>(type: "int", nullable: false),
                    MontoUnitario = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Cantidad = table.Column<int>(type: "int", nullable: false),
                    Total = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    MetodoPago = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Estado = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    DestinatarioNombre = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DestinatarioEmail = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Mensaje = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    FechaCompra = table.Column<DateTime>(type: "datetime2", nullable: false),
                    FechaPago = table.Column<DateTime>(type: "datetime2", nullable: true),
                    TransaccionPagoId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    ComprobanteUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    FechaComprobante = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ComprasTarjetaRegalo", x => x.CompraTarjetaRegaloId);
                    table.ForeignKey(
                        name: "FK_ComprasTarjetaRegalo_Usuarios_UsuarioId",
                        column: x => x.UsuarioId,
                        principalTable: "Usuarios",
                        principalColumn: "UsuarioId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MontosTarjetaRegalo",
                columns: table => new
                {
                    MontoTarjetaRegaloId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Monto = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Activo = table.Column<bool>(type: "bit", nullable: false),
                    Orden = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MontosTarjetaRegalo", x => x.MontoTarjetaRegaloId);
                });

            migrationBuilder.CreateTable(
                name: "TarjetasRegalo",
                columns: table => new
                {
                    TarjetaRegaloId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Codigo = table.Column<string>(type: "nvarchar(19)", maxLength: 19, nullable: false),
                    MontoInicial = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Saldo = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    Estado = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    FechaEmision = table.Column<DateTime>(type: "datetime2", nullable: false),
                    FechaVencimiento = table.Column<DateTime>(type: "datetime2", nullable: true),
                    Origen = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    CompradorUsuarioId = table.Column<int>(type: "int", nullable: true),
                    DestinatarioNombre = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DestinatarioEmail = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Mensaje = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CompraTarjetaRegaloId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TarjetasRegalo", x => x.TarjetaRegaloId);
                    table.ForeignKey(
                        name: "FK_TarjetasRegalo_ComprasTarjetaRegalo_CompraTarjetaRegaloId",
                        column: x => x.CompraTarjetaRegaloId,
                        principalTable: "ComprasTarjetaRegalo",
                        principalColumn: "CompraTarjetaRegaloId",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_TarjetasRegalo_Usuarios_CompradorUsuarioId",
                        column: x => x.CompradorUsuarioId,
                        principalTable: "Usuarios",
                        principalColumn: "UsuarioId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MovimientosTarjetaRegalo",
                columns: table => new
                {
                    MovimientoTarjetaRegaloId = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TarjetaRegaloId = table.Column<int>(type: "int", nullable: false),
                    Tipo = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Monto = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    SaldoResultante = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    PedidoId = table.Column<int>(type: "int", nullable: true),
                    Fecha = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Detalle = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MovimientosTarjetaRegalo", x => x.MovimientoTarjetaRegaloId);
                    table.ForeignKey(
                        name: "FK_MovimientosTarjetaRegalo_Pedidos_PedidoId",
                        column: x => x.PedidoId,
                        principalTable: "Pedidos",
                        principalColumn: "PedidoId",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_MovimientosTarjetaRegalo_TarjetasRegalo_TarjetaRegaloId",
                        column: x => x.TarjetaRegaloId,
                        principalTable: "TarjetasRegalo",
                        principalColumn: "TarjetaRegaloId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Pedidos_TarjetaRegaloId",
                table: "Pedidos",
                column: "TarjetaRegaloId");

            migrationBuilder.CreateIndex(
                name: "IX_ComprasTarjetaRegalo_Estado",
                table: "ComprasTarjetaRegalo",
                column: "Estado");

            migrationBuilder.CreateIndex(
                name: "IX_ComprasTarjetaRegalo_FechaCompra",
                table: "ComprasTarjetaRegalo",
                column: "FechaCompra");

            migrationBuilder.CreateIndex(
                name: "IX_ComprasTarjetaRegalo_TransaccionPagoId",
                table: "ComprasTarjetaRegalo",
                column: "TransaccionPagoId");

            migrationBuilder.CreateIndex(
                name: "IX_ComprasTarjetaRegalo_UsuarioId",
                table: "ComprasTarjetaRegalo",
                column: "UsuarioId");

            migrationBuilder.CreateIndex(
                name: "IX_MontosTarjetaRegalo_Monto",
                table: "MontosTarjetaRegalo",
                column: "Monto",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MovimientosTarjetaRegalo_Fecha",
                table: "MovimientosTarjetaRegalo",
                column: "Fecha");

            migrationBuilder.CreateIndex(
                name: "IX_MovimientosTarjetaRegalo_PedidoId",
                table: "MovimientosTarjetaRegalo",
                column: "PedidoId");

            migrationBuilder.CreateIndex(
                name: "IX_MovimientosTarjetaRegalo_TarjetaRegaloId",
                table: "MovimientosTarjetaRegalo",
                column: "TarjetaRegaloId");

            migrationBuilder.CreateIndex(
                name: "IX_TarjetasRegalo_Codigo",
                table: "TarjetasRegalo",
                column: "Codigo",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_TarjetasRegalo_CompradorUsuarioId",
                table: "TarjetasRegalo",
                column: "CompradorUsuarioId");

            migrationBuilder.CreateIndex(
                name: "IX_TarjetasRegalo_CompraTarjetaRegaloId",
                table: "TarjetasRegalo",
                column: "CompraTarjetaRegaloId");

            migrationBuilder.CreateIndex(
                name: "IX_TarjetasRegalo_DestinatarioEmail",
                table: "TarjetasRegalo",
                column: "DestinatarioEmail");

            migrationBuilder.CreateIndex(
                name: "IX_TarjetasRegalo_Estado",
                table: "TarjetasRegalo",
                column: "Estado");

            migrationBuilder.AddForeignKey(
                name: "FK_Pedidos_TarjetasRegalo_TarjetaRegaloId",
                table: "Pedidos",
                column: "TarjetaRegaloId",
                principalTable: "TarjetasRegalo",
                principalColumn: "TarjetaRegaloId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Pedidos_TarjetasRegalo_TarjetaRegaloId",
                table: "Pedidos");

            migrationBuilder.DropTable(
                name: "MontosTarjetaRegalo");

            migrationBuilder.DropTable(
                name: "MovimientosTarjetaRegalo");

            migrationBuilder.DropTable(
                name: "TarjetasRegalo");

            migrationBuilder.DropTable(
                name: "ComprasTarjetaRegalo");

            migrationBuilder.DropIndex(
                name: "IX_Pedidos_TarjetaRegaloId",
                table: "Pedidos");

            migrationBuilder.DropColumn(
                name: "MontoConTarjetaRegalo",
                table: "Pedidos");

            migrationBuilder.DropColumn(
                name: "TarjetaRegaloId",
                table: "Pedidos");
        }
    }
}
