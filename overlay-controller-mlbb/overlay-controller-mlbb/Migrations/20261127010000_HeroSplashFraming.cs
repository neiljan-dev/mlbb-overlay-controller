using Microsoft.EntityFrameworkCore.Migrations;

namespace Migrations;

public partial class HeroSplashFraming : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("SplashFrame", "Heroes", type: "TEXT", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("SplashFrame", "Heroes");
    }
}
