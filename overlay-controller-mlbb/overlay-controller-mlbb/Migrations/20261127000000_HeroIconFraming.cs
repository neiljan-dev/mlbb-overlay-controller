using Microsoft.EntityFrameworkCore.Migrations;

namespace Migrations;

public partial class HeroIconFraming : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>("PickFrame", "Heroes", type: "TEXT", nullable: true);
        migrationBuilder.AddColumn<string>("BanFrame", "Heroes", type: "TEXT", nullable: true);
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn("PickFrame", "Heroes");
        migrationBuilder.DropColumn("BanFrame", "Heroes");
    }
}
