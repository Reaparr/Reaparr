using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Reaparr.Data.Migrations;

/// <inheritdoc />
public partial class _20261225115646_AddPlexServerStateAndSnapshotsAndAccountSubscriptions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "CapabilitiesJson",
            table: "PlexServers",
            type: "TEXT",
            nullable: true)
            .Annotation("Relational:ColumnOrder", 26);

        migrationBuilder.AddColumn<DateTimeOffset>(
            name: "CapabilitiesUpdatedAt",
            table: "PlexServers",
            type: "TEXT",
            nullable: true)
            .Annotation("Relational:ColumnOrder", 27);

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
            name: "LocationCity",
            table: "PlexServers",
            type: "TEXT",
            nullable: true)
            .Annotation("Relational:ColumnOrder", 30);

        migrationBuilder.AddColumn<string>(
            name: "LocationCountryCode",
            table: "PlexServers",
            type: "TEXT",
            nullable: true)
            .Annotation("Relational:ColumnOrder", 29);

        migrationBuilder.AddColumn<string>(
            name: "LocationPublicAddress",
            table: "PlexServers",
            type: "TEXT",
            nullable: true)
            .Annotation("Relational:ColumnOrder", 28);

        migrationBuilder.AddColumn<string>(
            name: "LocationTimeZone",
            table: "PlexServers",
            type: "TEXT",
            nullable: true)
            .Annotation("Relational:ColumnOrder", 31);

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
            name: "CapabilitiesJson",
            table: "PlexServers");

        migrationBuilder.DropColumn(
            name: "CapabilitiesUpdatedAt",
            table: "PlexServers");

        migrationBuilder.DropColumn(
            name: "DeletionState",
            table: "PlexServers");

        migrationBuilder.DropColumn(
            name: "LocationCity",
            table: "PlexServers");

        migrationBuilder.DropColumn(
            name: "LocationCountryCode",
            table: "PlexServers");

        migrationBuilder.DropColumn(
            name: "LocationPublicAddress",
            table: "PlexServers");

        migrationBuilder.DropColumn(
            name: "LocationTimeZone",
            table: "PlexServers");

        migrationBuilder.DropColumn(
            name: "SubscriptionStatus",
            table: "PlexAccounts");
    }
}
