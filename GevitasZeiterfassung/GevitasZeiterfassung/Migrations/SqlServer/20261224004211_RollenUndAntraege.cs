using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GevitasZeiterfassung.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class RollenUndAntraege : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<DateOnly>(
                name: "Datum",
                table: "Zeits",
                type: "date",
                nullable: false,
                oldClrType: typeof(DateTime),
                oldType: "datetime2");

            migrationBuilder.AddColumn<int>(
                name: "Art",
                table: "Zeits",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTime>(
                name: "GeaendertAm",
                table: "Zeits",
                type: "datetime2",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.AddColumn<string>(
                name: "Abteilung",
                table: "Users",
                type: "nvarchar(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AbweichenderGenehmigerId",
                table: "Users",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Aktiv",
                table: "Users",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<string>(
                name: "DashboardKacheln",
                table: "Users",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "Eintrittsdatum",
                table: "Users",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.AddColumn<DateOnly>(
                name: "ErfassungAb",
                table: "Users",
                type: "date",
                nullable: false,
                defaultValue: new DateOnly(1, 1, 1));

            migrationBuilder.AddColumn<int>(
                name: "Jahresurlaub",
                table: "Users",
                type: "int",
                nullable: false,
                defaultValue: 30);

            migrationBuilder.AddColumn<int>(
                name: "ResturlaubZuBeginn",
                table: "Users",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Rolle",
                table: "Users",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "SollMinutenProTag",
                table: "Users",
                type: "int",
                nullable: false,
                defaultValue: 480);

            migrationBuilder.AddColumn<int>(
                name: "VorgesetzterId",
                table: "Users",
                type: "int",
                nullable: true);

            // Vorhandene Personen behalten ihre Rechte und Zeiten. Ihre Konten beginnen heute bei null.
            // EXEC, weil SQL Server sonst schon beim Prüfen über die noch fehlenden Spalten stolpert.
            migrationBuilder.Sql("""
                EXEC(N'UPDATE Users SET
                    Rolle = CASE WHEN Gruppe = ''Admin'' THEN 3 ELSE 0 END,
                    Eintrittsdatum = DATEFROMPARTS(YEAR(GETDATE()), 1, 1),
                    ErfassungAb = GETDATE();
                UPDATE u SET Personalnummer = CONCAT(u.Personalnummer, ''-'', u.UserID) FROM Users AS u
                    WHERE EXISTS (SELECT 1 FROM Users AS v WHERE v.Personalnummer = u.Personalnummer AND v.UserID < u.UserID);')
                """);

            migrationBuilder.DropColumn(
                name: "Gruppe",
                table: "Users");

            migrationBuilder.CreateTable(
                name: "Abwesenheitsarten",
                columns: table => new
                {
                    Code = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Farbe = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Wirkung = table.Column<int>(type: "int", nullable: false),
                    ZaehltAlsUrlaub = table.Column<bool>(type: "bit", nullable: false),
                    MaxKalendertage = table.Column<int>(type: "int", nullable: true),
                    NachweisErforderlich = table.Column<bool>(type: "bit", nullable: false),
                    NurPersonal = table.Column<bool>(type: "bit", nullable: false),
                    UmbuchenNach = table.Column<string>(type: "nvarchar(10)", maxLength: 10, nullable: true),
                    Sortierung = table.Column<int>(type: "int", nullable: false),
                    Aktiv = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Abwesenheitsarten", x => x.Code);
                });

            migrationBuilder.CreateTable(
                name: "Benachrichtigungen",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MitarbeiterId = table.Column<int>(type: "int", nullable: false),
                    Titel = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Text = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    Link = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ErstelltAm = table.Column<DateTime>(type: "datetime2", nullable: false),
                    Gelesen = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Benachrichtigungen", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Benachrichtigungen_Users_MitarbeiterId",
                        column: x => x.MitarbeiterId,
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Buchungsprotokolle",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MitarbeiterId = table.Column<int>(type: "int", nullable: false),
                    Datum = table.Column<DateOnly>(type: "date", nullable: false),
                    Details = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    Bemerkung = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Zeitpunkt = table.Column<DateTime>(type: "datetime2", nullable: false),
                    AusgefuehrtVonName = table.Column<string>(type: "nvarchar(210)", maxLength: 210, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Buchungsprotokolle", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Buchungsprotokolle_Users_MitarbeiterId",
                        column: x => x.MitarbeiterId,
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Kontobuchungen",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MitarbeiterId = table.Column<int>(type: "int", nullable: false),
                    Datum = table.Column<DateOnly>(type: "date", nullable: false),
                    Konto = table.Column<int>(type: "int", nullable: false),
                    Minuten = table.Column<int>(type: "int", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Bemerkung = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Vorgang = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Storniert = table.Column<bool>(type: "bit", nullable: false),
                    ErstelltVonId = table.Column<int>(type: "int", nullable: false),
                    ErstelltAm = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Kontobuchungen", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Kontobuchungen_Users_MitarbeiterId",
                        column: x => x.MitarbeiterId,
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Regelquittierungen",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MitarbeiterId = table.Column<int>(type: "int", nullable: false),
                    Datum = table.Column<DateOnly>(type: "date", nullable: false),
                    Regelcode = table.Column<string>(type: "nvarchar(50)", maxLength: 50, nullable: false),
                    QuittiertAm = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Regelquittierungen", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Regelquittierungen_Users_MitarbeiterId",
                        column: x => x.MitarbeiterId,
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Tagesbemerkungen",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MitarbeiterId = table.Column<int>(type: "int", nullable: false),
                    Datum = table.Column<DateOnly>(type: "date", nullable: false),
                    Text = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    GeaendertAm = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Tagesbemerkungen", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Tagesbemerkungen_Users_MitarbeiterId",
                        column: x => x.MitarbeiterId,
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Tagesberechtigungen",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MitarbeiterId = table.Column<int>(type: "int", nullable: false),
                    Datum = table.Column<DateOnly>(type: "date", nullable: false),
                    ArbeitUeber10Stunden = table.Column<bool>(type: "bit", nullable: false),
                    ArbeitVorRahmen = table.Column<bool>(type: "bit", nullable: false),
                    ArbeitNachRahmen = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Tagesberechtigungen", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Tagesberechtigungen_Users_MitarbeiterId",
                        column: x => x.MitarbeiterId,
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Abwesenheiten",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MitarbeiterId = table.Column<int>(type: "int", nullable: false),
                    ArtCode = table.Column<string>(type: "nvarchar(10)", nullable: false),
                    Von = table.Column<DateOnly>(type: "date", nullable: false),
                    Bis = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Bemerkung = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    ErstelltAm = table.Column<DateTime>(type: "datetime2", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Abwesenheiten", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Abwesenheiten_Abwesenheitsarten_ArtCode",
                        column: x => x.ArtCode,
                        principalTable: "Abwesenheitsarten",
                        principalColumn: "Code");
                    table.ForeignKey(
                        name: "FK_Abwesenheiten_Users_MitarbeiterId",
                        column: x => x.MitarbeiterId,
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Antraege",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    AntragstellerId = table.Column<int>(type: "int", nullable: false),
                    Art = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    Von = table.Column<DateOnly>(type: "date", nullable: false),
                    Bis = table.Column<DateOnly>(type: "date", nullable: false),
                    AbwesenheitId = table.Column<int>(type: "int", nullable: true),
                    Bemerkung = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    GenehmigerId = table.Column<int>(type: "int", nullable: true),
                    Stufe = table.Column<int>(type: "int", nullable: false),
                    Stufen = table.Column<int>(type: "int", nullable: false),
                    Entscheidungsbemerkung = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    EntschiedenVonId = table.Column<int>(type: "int", nullable: true),
                    ErstelltAm = table.Column<DateTime>(type: "datetime2", nullable: false),
                    EntschiedenAm = table.Column<DateTime>(type: "datetime2", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Antraege", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Antraege_Abwesenheiten_AbwesenheitId",
                        column: x => x.AbwesenheitId,
                        principalTable: "Abwesenheiten",
                        principalColumn: "Id");
                    table.ForeignKey(
                        name: "FK_Antraege_Users_AntragstellerId",
                        column: x => x.AntragstellerId,
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Antraege_Users_EntschiedenVonId",
                        column: x => x.EntschiedenVonId,
                        principalTable: "Users",
                        principalColumn: "UserID");
                    table.ForeignKey(
                        name: "FK_Antraege_Users_GenehmigerId",
                        column: x => x.GenehmigerId,
                        principalTable: "Users",
                        principalColumn: "UserID");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Users_AbweichenderGenehmigerId",
                table: "Users",
                column: "AbweichenderGenehmigerId");

            migrationBuilder.CreateIndex(
                name: "IX_Users_Personalnummer",
                table: "Users",
                column: "Personalnummer",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Users_VorgesetzterId",
                table: "Users",
                column: "VorgesetzterId");

            migrationBuilder.CreateIndex(
                name: "IX_Abwesenheiten_ArtCode",
                table: "Abwesenheiten",
                column: "ArtCode");

            migrationBuilder.CreateIndex(
                name: "IX_Abwesenheiten_MitarbeiterId_Von_Bis",
                table: "Abwesenheiten",
                columns: new[] { "MitarbeiterId", "Von", "Bis" });

            migrationBuilder.CreateIndex(
                name: "IX_Antraege_AbwesenheitId",
                table: "Antraege",
                column: "AbwesenheitId");

            migrationBuilder.CreateIndex(
                name: "IX_Antraege_AntragstellerId_Status",
                table: "Antraege",
                columns: new[] { "AntragstellerId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Antraege_EntschiedenVonId",
                table: "Antraege",
                column: "EntschiedenVonId");

            migrationBuilder.CreateIndex(
                name: "IX_Antraege_GenehmigerId_Status",
                table: "Antraege",
                columns: new[] { "GenehmigerId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Benachrichtigungen_MitarbeiterId_Gelesen",
                table: "Benachrichtigungen",
                columns: new[] { "MitarbeiterId", "Gelesen" });

            migrationBuilder.CreateIndex(
                name: "IX_Buchungsprotokolle_MitarbeiterId_Datum",
                table: "Buchungsprotokolle",
                columns: new[] { "MitarbeiterId", "Datum" });

            migrationBuilder.CreateIndex(
                name: "IX_Kontobuchungen_MitarbeiterId_Datum",
                table: "Kontobuchungen",
                columns: new[] { "MitarbeiterId", "Datum" });

            migrationBuilder.CreateIndex(
                name: "IX_Kontobuchungen_Vorgang",
                table: "Kontobuchungen",
                column: "Vorgang");

            migrationBuilder.CreateIndex(
                name: "IX_Regelquittierungen_MitarbeiterId_Datum_Regelcode",
                table: "Regelquittierungen",
                columns: new[] { "MitarbeiterId", "Datum", "Regelcode" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Tagesbemerkungen_MitarbeiterId_Datum",
                table: "Tagesbemerkungen",
                columns: new[] { "MitarbeiterId", "Datum" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Tagesberechtigungen_MitarbeiterId_Datum",
                table: "Tagesberechtigungen",
                columns: new[] { "MitarbeiterId", "Datum" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Users_Users_AbweichenderGenehmigerId",
                table: "Users",
                column: "AbweichenderGenehmigerId",
                principalTable: "Users",
                principalColumn: "UserID");

            migrationBuilder.AddForeignKey(
                name: "FK_Users_Users_VorgesetzterId",
                table: "Users",
                column: "VorgesetzterId",
                principalTable: "Users",
                principalColumn: "UserID");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Users_Users_AbweichenderGenehmigerId",
                table: "Users");

            migrationBuilder.DropForeignKey(
                name: "FK_Users_Users_VorgesetzterId",
                table: "Users");

            migrationBuilder.DropTable(
                name: "Antraege");

            migrationBuilder.DropTable(
                name: "Benachrichtigungen");

            migrationBuilder.DropTable(
                name: "Buchungsprotokolle");

            migrationBuilder.DropTable(
                name: "Kontobuchungen");

            migrationBuilder.DropTable(
                name: "Regelquittierungen");

            migrationBuilder.DropTable(
                name: "Tagesbemerkungen");

            migrationBuilder.DropTable(
                name: "Tagesberechtigungen");

            migrationBuilder.DropTable(
                name: "Abwesenheiten");

            migrationBuilder.DropTable(
                name: "Abwesenheitsarten");

            migrationBuilder.DropIndex(
                name: "IX_Users_AbweichenderGenehmigerId",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_Personalnummer",
                table: "Users");

            migrationBuilder.DropIndex(
                name: "IX_Users_VorgesetzterId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Art",
                table: "Zeits");

            migrationBuilder.DropColumn(
                name: "GeaendertAm",
                table: "Zeits");

            migrationBuilder.DropColumn(
                name: "Abteilung",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AbweichenderGenehmigerId",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Aktiv",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "DashboardKacheln",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Eintrittsdatum",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ErfassungAb",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "Jahresurlaub",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ResturlaubZuBeginn",
                table: "Users");

            migrationBuilder.AddColumn<string>(
                name: "Gruppe",
                table: "Users",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "");

            migrationBuilder.Sql("EXEC(N'UPDATE Users SET Gruppe = CASE WHEN Rolle = 3 THEN ''Admin'' ELSE ''Mitarbeiter'' END')");

            migrationBuilder.DropColumn(
                name: "Rolle",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "SollMinutenProTag",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "VorgesetzterId",
                table: "Users");

            migrationBuilder.AlterColumn<DateTime>(
                name: "Datum",
                table: "Zeits",
                type: "datetime2",
                nullable: false,
                oldClrType: typeof(DateOnly),
                oldType: "date");
        }
    }
}
