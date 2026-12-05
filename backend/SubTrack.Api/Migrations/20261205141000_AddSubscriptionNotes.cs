using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SubTrack.Api.Migrations
{
    public partial class AddSubscriptionNotes : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Notes",
                table: "subscriptions",
                type: "text",
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Notes",
                table: "subscriptions");
        }
    }
}
