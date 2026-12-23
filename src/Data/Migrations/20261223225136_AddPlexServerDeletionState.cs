using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Reaparr.Data.Migrations;

/// <inheritdoc />
public partial class _20261223225136_AddPlexServerDeletionState : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "DeletionState",
            table: "PlexServers",
            type: "TEXT",
            unicode: false,
            maxLength: 50,
            nullable: false,
            defaultValue: "Active")
            .Annotation("Relational:ColumnOrder", 25);

        migrationBuilder.AddColumn<string>(
            name: "SubscriptionStatus",
            table: "PlexAccounts",
            type: "TEXT",
            unicode: false,
            maxLength: 20,
            nullable: false,
            defaultValue: "Unknown")
            .Annotation("Relational:ColumnOrder", 15);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "DeletionState",
            table: "PlexServers");

        migrationBuilder.DropColumn(
            name: "SubscriptionStatus",
            table: "PlexAccounts");
    }
}
