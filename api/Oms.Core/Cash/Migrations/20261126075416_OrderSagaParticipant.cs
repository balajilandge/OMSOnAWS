using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Oms.Core.Cash.Migrations
{
    /// <inheritdoc />
    public partial class OrderSagaParticipant : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Reason",
                table: "Reservations",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "SagaId",
                table: "Reservations",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Side",
                table: "Reservations",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Buy");   // existing rows are all buy-order holds
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Reason",
                table: "Reservations");

            migrationBuilder.DropColumn(
                name: "SagaId",
                table: "Reservations");

            migrationBuilder.DropColumn(
                name: "Side",
                table: "Reservations");
        }
    }
}
