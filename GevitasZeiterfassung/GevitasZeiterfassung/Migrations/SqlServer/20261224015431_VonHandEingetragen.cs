using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GevitasZeiterfassung.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class VonHandEingetragen : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "BeginnVonHand",
                table: "Zeits",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "EndeVonHand",
                table: "Zeits",
                type: "bit",
                nullable: false,
                defaultValue: false);

            // Für vorhandene Buchungen steht im Verlauf, ob sie gestempelt („08:00, P10“) oder eingetippt („08:00 – 12:00“) wurden.
            migrationBuilder.Sql("""
                UPDATE Zeits SET BeginnVonHand = 1 WHERE EXISTS (
                    SELECT 1 FROM Buchungsprotokolle p WHERE p.MitarbeiterId = Zeits.UserID AND p.Datum = Zeits.Datum AND (
                        p.Details LIKE N'Hinzugefügt: ' + CONVERT(nvarchar(5), Zeits.Beginn, 108) + N' – %'
                        OR (p.Details LIKE N'Geändert: % → ' + CONVERT(nvarchar(5), Zeits.Beginn, 108) + N' – %'
                            AND p.Details NOT LIKE N'Geändert: ' + CONVERT(nvarchar(5), Zeits.Beginn, 108) + N' – %')));
                """);
            migrationBuilder.Sql("""
                UPDATE Zeits SET EndeVonHand = 1 WHERE Ende IS NOT NULL AND EXISTS (
                    SELECT 1 FROM Buchungsprotokolle p WHERE p.MitarbeiterId = Zeits.UserID AND p.Datum = Zeits.Datum AND (
                        p.Details LIKE N'Hinzugefügt: __:__ – ' + CONVERT(nvarchar(5), Zeits.Ende, 108) + N'%'
                        OR (p.Details LIKE N'Geändert: % → __:__ – ' + CONVERT(nvarchar(5), Zeits.Ende, 108) + N'%'
                            AND p.Details NOT LIKE N'Geändert: __:__ – ' + CONVERT(nvarchar(5), Zeits.Ende, 108) + N'%')));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BeginnVonHand",
                table: "Zeits");

            migrationBuilder.DropColumn(
                name: "EndeVonHand",
                table: "Zeits");
        }
    }
}
