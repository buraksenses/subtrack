using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SubTrack.Api.Migrations
{
    public partial class AddAuthSessionClientLabel : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ClientLabel",
                table: "auth_sessions",
                type: "character varying(80)",
                maxLength: 80,
                nullable: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "ClientLabel", table: "auth_sessions");
        }
    }
}
