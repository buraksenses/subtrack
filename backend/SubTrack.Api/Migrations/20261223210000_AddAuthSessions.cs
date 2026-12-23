using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SubTrack.Api.Migrations
{
    public partial class AddAuthSessions : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "auth_sessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<string>(type: "text", nullable: false),
                    SecurityStamp = table.Column<string>(type: "text", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    RevokedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_auth_sessions", x => x.Id);
                    table.ForeignKey("FK_auth_sessions_AspNetUsers_UserId", x => x.UserId,
                        "AspNetUsers", "Id", onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "session_refresh_tokens",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    SessionId = table.Column<Guid>(type: "uuid", nullable: false),
                    TokenHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UsedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_session_refresh_tokens", x => x.Id);
                    table.ForeignKey("FK_session_refresh_tokens_auth_sessions_SessionId", x => x.SessionId,
                        "auth_sessions", "Id", onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex("IX_auth_sessions_UserId", "auth_sessions", "UserId");
            migrationBuilder.CreateIndex("IX_auth_sessions_ExpiresAt", "auth_sessions", "ExpiresAt");
            migrationBuilder.CreateIndex("IX_session_refresh_tokens_TokenHash", "session_refresh_tokens", "TokenHash", unique: true);
            migrationBuilder.CreateIndex("IX_session_refresh_tokens_SessionId", "session_refresh_tokens", "SessionId",
                unique: true, filter: "\"UsedAt\" IS NULL");
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable("session_refresh_tokens");
            migrationBuilder.DropTable("auth_sessions");
        }
    }
}
