using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GZCTF.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomScoreFormula : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FormulaExpression",
                table: "GameScoreCalculationSnapshots",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CustomFormulaRoundingDigits",
                table: "Games",
                type: "integer",
                nullable: false,
                defaultValue: 2);

            migrationBuilder.AddColumn<string>(
                name: "CustomTotalFormula",
                table: "Games",
                type: "character varying(2000)",
                maxLength: 2000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FormulaExpression",
                table: "GameScoreCalculationSnapshots");

            migrationBuilder.DropColumn(
                name: "CustomFormulaRoundingDigits",
                table: "Games");

            migrationBuilder.DropColumn(
                name: "CustomTotalFormula",
                table: "Games");
        }
    }
}
