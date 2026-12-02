using TNO.DAL;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TNO.DAL.Migrations
{
    /// <inheritdoc />
    public partial class _1518 : SeedMigration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            PreUp(migrationBuilder);
            migrationBuilder.AlterColumn<string>(
                name: "value",
                table: "setting",
                type: "text",
                nullable: false,
                defaultValueSql: "''",
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500,
                oldDefaultValueSql: "''");
            PostUp(migrationBuilder);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            PreDown(migrationBuilder);
            migrationBuilder.AlterColumn<string>(
                name: "value",
                table: "setting",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                defaultValueSql: "''",
                oldClrType: typeof(string),
                oldType: "text",
                oldDefaultValueSql: "''");
            PostDown(migrationBuilder);
        }
    }
}
