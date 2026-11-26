using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oms.Core.Orders.Migrations
{
    /// <inheritdoc />
    public partial class OrderSaga : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OrderSagas",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TenantId = table.Column<string>(type: "nvarchar(8)", maxLength: 8, nullable: false),
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    OrderNumber = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    Side = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: true),
                    State = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    AfterRelease = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    DeadlineAt = table.Column<DateTime>(type: "datetime2", nullable: true),
                    LastError = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderSagas", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "OrderSagaSteps",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<string>(type: "nvarchar(8)", maxLength: 8, nullable: false),
                    SagaId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    At = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Step = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    Detail = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderSagaSteps", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrderSagaSteps_OrderSagas_SagaId",
                        column: x => x.SagaId,
                        principalTable: "OrderSagas",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OrderSagas_TenantId",
                table: "OrderSagas",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderSagas_TenantId_DeadlineAt",
                table: "OrderSagas",
                columns: new[] { "TenantId", "DeadlineAt" });

            migrationBuilder.CreateIndex(
                name: "IX_OrderSagas_TenantId_OrderId",
                table: "OrderSagas",
                columns: new[] { "TenantId", "OrderId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_OrderSagas_TenantId_State",
                table: "OrderSagas",
                columns: new[] { "TenantId", "State" });

            migrationBuilder.CreateIndex(
                name: "IX_OrderSagaSteps_SagaId",
                table: "OrderSagaSteps",
                column: "SagaId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderSagaSteps_TenantId",
                table: "OrderSagaSteps",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OrderSagaSteps");

            migrationBuilder.DropTable(
                name: "OrderSagas");
        }
    }
}
