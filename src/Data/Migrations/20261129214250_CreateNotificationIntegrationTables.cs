using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Reaparr.Data.Migrations;

/// <inheritdoc />
public partial class _20261129214250_CreateNotificationIntegrationTables : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "IntegrationsApprise",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                DisplayName = table.Column<string>(type: "TEXT", nullable: false),
                Enabled = table.Column<bool>(type: "INTEGER", nullable: false),
                Url = table.Column<string>(type: "TEXT", nullable: false),
                HeaderValue = table.Column<string>(type: "TEXT", nullable: true),
                HeaderName = table.Column<string>(type: "TEXT", nullable: true),
                DisabledEvents = table.Column<string>(type: "TEXT", nullable: false),
                ConfigId = table.Column<string>(type: "TEXT", nullable: false),
                Tag = table.Column<string>(type: "TEXT", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IntegrationsApprise", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "IntegrationsWebhook",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                DisplayName = table.Column<string>(type: "TEXT", nullable: false),
                Enabled = table.Column<bool>(type: "INTEGER", nullable: false),
                Url = table.Column<string>(type: "TEXT", nullable: false),
                HeaderValue = table.Column<string>(type: "TEXT", nullable: true),
                HeaderName = table.Column<string>(type: "TEXT", nullable: true),
                DisabledEvents = table.Column<string>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_IntegrationsWebhook", x => x.Id);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "IntegrationsApprise");

        migrationBuilder.DropTable(
            name: "IntegrationsWebhook");
    }
}
