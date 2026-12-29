using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Reaparr.Data.Migrations;

/// <inheritdoc />
public partial class _20261229002602_GroupDownloadNotifications : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "FailureStatus",
            table: "Notifications",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "PlexServerId",
            table: "Notifications",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Notifications_PlexServerId_FailureStatus",
            table: "Notifications",
            columns: new[] { "PlexServerId", "FailureStatus" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Notifications_PlexServerId_FailureStatus",
            table: "Notifications");

        migrationBuilder.DropColumn(
            name: "FailureStatus",
            table: "Notifications");

        migrationBuilder.DropColumn(
            name: "PlexServerId",
            table: "Notifications");
    }
}
