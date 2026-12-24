using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace GevitasZeiterfassung.Migrations.Postgres
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Abwesenheitsarten",
                columns: table => new
                {
                    Code = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: false),
                    Name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                    Farbe = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    Wirkung = table.Column<int>(type: "integer", nullable: false),
                    ZaehltAlsUrlaub = table.Column<bool>(type: "boolean", nullable: false),
                    MaxKalendertage = table.Column<int>(type: "integer", nullable: true),
                    NachweisErforderlich = table.Column<bool>(type: "boolean", nullable: false),
                    NurPersonal = table.Column<bool>(type: "boolean", nullable: false),
                    UmbuchenNach = table.Column<string>(type: "character varying(10)", maxLength: 10, nullable: true),
                    Sortierung = table.Column<int>(type: "integer", nullable: false),
                    Aktiv = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Abwesenheitsarten", x => x.Code);
                });

            migrationBuilder.CreateTable(
                name: "Users",
                columns: table => new
                {
                    UserID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Personalnummer = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Nachname = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Vorname = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Abteilung = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Rolle = table.Column<int>(type: "integer", nullable: false),
                    VorgesetzterId = table.Column<int>(type: "integer", nullable: true),
                    AbweichenderGenehmigerId = table.Column<int>(type: "integer", nullable: true),
                    SollMinutenProTag = table.Column<int>(type: "integer", nullable: false),
                    Jahresurlaub = table.Column<int>(type: "integer", nullable: false),
                    ResturlaubZuBeginn = table.Column<int>(type: "integer", nullable: true),
                    Eintrittsdatum = table.Column<DateOnly>(type: "date", nullable: false),
                    ErfassungAb = table.Column<DateOnly>(type: "date", nullable: false),
                    Aktiv = table.Column<bool>(type: "boolean", nullable: false),
                    Password = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    PasswortAendern = table.Column<bool>(type: "boolean", nullable: false),
                    Email = table.Column<string>(type: "character varying(254)", maxLength: 254, nullable: true),
                    ErinnerungAktiv = table.Column<bool>(type: "boolean", nullable: false),
                    DashboardKacheln = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Users", x => x.UserID);
                    table.ForeignKey(
                        name: "FK_Users_Users_AbweichenderGenehmigerId",
                        column: x => x.AbweichenderGenehmigerId,
                        principalTable: "Users",
                        principalColumn: "UserID");
                    table.ForeignKey(
                        name: "FK_Users_Users_VorgesetzterId",
                        column: x => x.VorgesetzterId,
                        principalTable: "Users",
                        principalColumn: "UserID");
                });

            migrationBuilder.CreateTable(
                name: "Abwesenheiten",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    MitarbeiterId = table.Column<int>(type: "integer", nullable: false),
                    ArtCode = table.Column<string>(type: "character varying(10)", nullable: false),
                    Von = table.Column<DateOnly>(type: "date", nullable: false),
                    Bis = table.Column<DateOnly>(type: "date", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Bemerkung = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    ErstelltAm = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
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
                name: "Benachrichtigungen",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    MitarbeiterId = table.Column<int>(type: "integer", nullable: false),
                    Titel = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Text = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    Link = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    ErstelltAm = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    Gelesen = table.Column<bool>(type: "boolean", nullable: false)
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
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    MitarbeiterId = table.Column<int>(type: "integer", nullable: false),
                    Datum = table.Column<DateOnly>(type: "date", nullable: false),
                    Details = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Bemerkung = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Zeitpunkt = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    AusgefuehrtVonName = table.Column<string>(type: "character varying(210)", maxLength: 210, nullable: false)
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
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    MitarbeiterId = table.Column<int>(type: "integer", nullable: false),
                    Datum = table.Column<DateOnly>(type: "date", nullable: false),
                    Konto = table.Column<int>(type: "integer", nullable: false),
                    Minuten = table.Column<int>(type: "integer", nullable: false),
                    Text = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: false),
                    Bemerkung = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Vorgang = table.Column<Guid>(type: "uuid", nullable: false),
                    Storniert = table.Column<bool>(type: "boolean", nullable: false),
                    ErstelltVonId = table.Column<int>(type: "integer", nullable: false),
                    ErstelltAm = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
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
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    MitarbeiterId = table.Column<int>(type: "integer", nullable: false),
                    Datum = table.Column<DateOnly>(type: "date", nullable: false),
                    Regelcode = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    QuittiertAm = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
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
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    MitarbeiterId = table.Column<int>(type: "integer", nullable: false),
                    Datum = table.Column<DateOnly>(type: "date", nullable: false),
                    Text = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    GeaendertAm = table.Column<DateTime>(type: "timestamp without time zone", nullable: false)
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
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    MitarbeiterId = table.Column<int>(type: "integer", nullable: false),
                    Datum = table.Column<DateOnly>(type: "date", nullable: false),
                    ArbeitUeber10Stunden = table.Column<bool>(type: "boolean", nullable: false),
                    ArbeitVorRahmen = table.Column<bool>(type: "boolean", nullable: false),
                    ArbeitNachRahmen = table.Column<bool>(type: "boolean", nullable: false)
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
                name: "Zeits",
                columns: table => new
                {
                    ZeitID = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    UserID = table.Column<int>(type: "integer", nullable: false),
                    Datum = table.Column<DateOnly>(type: "date", nullable: false),
                    Beginn = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    Ende = table.Column<TimeOnly>(type: "time without time zone", nullable: true),
                    Art = table.Column<int>(type: "integer", nullable: false),
                    BeginnVonHand = table.Column<bool>(type: "boolean", nullable: false),
                    EndeVonHand = table.Column<bool>(type: "boolean", nullable: false),
                    GeaendertAm = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    ErinnerungGesendet = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Zeits", x => x.ZeitID);
                    table.ForeignKey(
                        name: "FK_Zeits_Users_UserID",
                        column: x => x.UserID,
                        principalTable: "Users",
                        principalColumn: "UserID",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Antraege",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    AntragstellerId = table.Column<int>(type: "integer", nullable: false),
                    Art = table.Column<int>(type: "integer", nullable: false),
                    Status = table.Column<int>(type: "integer", nullable: false),
                    Von = table.Column<DateOnly>(type: "date", nullable: false),
                    Bis = table.Column<DateOnly>(type: "date", nullable: false),
                    AbwesenheitId = table.Column<int>(type: "integer", nullable: true),
                    Bemerkung = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    GenehmigerId = table.Column<int>(type: "integer", nullable: true),
                    Stufe = table.Column<int>(type: "integer", nullable: false),
                    Stufen = table.Column<int>(type: "integer", nullable: false),
                    Entscheidungsbemerkung = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    EntschiedenVonId = table.Column<int>(type: "integer", nullable: true),
                    ErstelltAm = table.Column<DateTime>(type: "timestamp without time zone", nullable: false),
                    EntschiedenAm = table.Column<DateTime>(type: "timestamp without time zone", nullable: true)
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
                name: "IX_Zeits_UserID_Datum",
                table: "Zeits",
                columns: new[] { "UserID", "Datum" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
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
                name: "Zeits");

            migrationBuilder.DropTable(
                name: "Abwesenheiten");

            migrationBuilder.DropTable(
                name: "Abwesenheitsarten");

            migrationBuilder.DropTable(
                name: "Users");
        }
    }
}
