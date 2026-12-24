using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GevitasZeiterfassung.Migrations
{
    /// <inheritdoc />
    public partial class StempeluhrUndEmail : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Zeits_UserID",
                table: "Zeits");

            migrationBuilder.DropColumn(
                name: "Arbeitszeit",
                table: "Zeits");

            migrationBuilder.DropColumn(
                name: "Zeitkonto",
                table: "Zeits");

            migrationBuilder.AlterColumn<TimeSpan>(
                name: "Ende",
                table: "Zeits",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(TimeSpan),
                oldType: "TEXT");

            migrationBuilder.AddColumn<bool>(
                name: "ErinnerungGesendet",
                table: "Zeits",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "Email",
                table: "Users",
                type: "TEXT",
                maxLength: 254,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ErinnerungAktiv",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "PasswortAendern",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateIndex(
                name: "IX_Zeits_UserID_Datum",
                table: "Zeits",
                columns: new[] { "UserID", "Datum" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Zeits_UserID_Datum",
                table: "Zeits");

            migrationBuilder.DropColumn(
                name: "ErinnerungGesendet",
                table: "Zeits");

            migrationBuilder.DropColumn(
                name: "Email",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "ErinnerungAktiv",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "PasswortAendern",
                table: "Users");

            migrationBuilder.AlterColumn<TimeSpan>(
                name: "Ende",
                table: "Zeits",
                type: "TEXT",
                nullable: false,
                defaultValue: new TimeSpan(0, 0, 0, 0, 0),
                oldClrType: typeof(TimeSpan),
                oldType: "TEXT",
                oldNullable: true);

            migrationBuilder.AddColumn<TimeSpan>(
                name: "Arbeitszeit",
                table: "Zeits",
                type: "TEXT",
                nullable: false,
                defaultValue: new TimeSpan(0, 0, 0, 0, 0));

            migrationBuilder.AddColumn<DateTime>(
                name: "Zeitkonto",
                table: "Zeits",
                type: "TEXT",
                nullable: false,
                defaultValue: new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified));

            migrationBuilder.CreateIndex(
                name: "IX_Zeits_UserID",
                table: "Zeits",
                column: "UserID");
        }
    }
}
