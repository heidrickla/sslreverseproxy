using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SslReverseProxy.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ConsoleAddress : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AcmeEmail",
                table: "Instance",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ConsoleOrigin",
                table: "Instance",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ProxyStopped",
                table: "Instance",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AcmeEmail",
                table: "Instance");

            migrationBuilder.DropColumn(
                name: "ConsoleOrigin",
                table: "Instance");

            migrationBuilder.DropColumn(
                name: "ProxyStopped",
                table: "Instance");
        }
    }
}
