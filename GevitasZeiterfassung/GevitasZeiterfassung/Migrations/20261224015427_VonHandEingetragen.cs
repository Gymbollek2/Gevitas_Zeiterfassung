using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GevitasZeiterfassung.Migrations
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
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "EndeVonHand",
                table: "Zeits",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            // Für vorhandene Buchungen steht im Verlauf, ob sie gestempelt („08:00, P10“) oder eingetippt („08:00 – 12:00“) wurden.
            migrationBuilder.Sql("""
                UPDATE Zeits SET BeginnVonHand = 1 WHERE EXISTS (
                    SELECT 1 FROM Buchungsprotokolle p WHERE p.MitarbeiterId = Zeits.UserID AND p.Datum = Zeits.Datum AND (
                        p.Details LIKE 'Hinzugefügt: ' || substr(Zeits.Beginn, 1, 5) || ' – %'
                        OR (p.Details LIKE 'Geändert: % → ' || substr(Zeits.Beginn, 1, 5) || ' – %'
                            AND p.Details NOT LIKE 'Geändert: ' || substr(Zeits.Beginn, 1, 5) || ' – %')));
                """);
            migrationBuilder.Sql("""
                UPDATE Zeits SET EndeVonHand = 1 WHERE Ende IS NOT NULL AND EXISTS (
                    SELECT 1 FROM Buchungsprotokolle p WHERE p.MitarbeiterId = Zeits.UserID AND p.Datum = Zeits.Datum AND (
                        p.Details LIKE 'Hinzugefügt: __:__ – ' || substr(Zeits.Ende, 1, 5) || '%'
                        OR (p.Details LIKE 'Geändert: % → __:__ – ' || substr(Zeits.Ende, 1, 5) || '%'
                            AND p.Details NOT LIKE 'Geändert: __:__ – ' || substr(Zeits.Ende, 1, 5) || '%')));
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
