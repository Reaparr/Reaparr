using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Reaparr.Data.Migrations;

/// <inheritdoc />
public partial class _20261227131215_AddPendingSyncCancellationAccount : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "PendingCancellationAccountId",
            table: "BackgroundJobLibrarySyncJobQueues",
            type: "INTEGER",
            nullable: true)
            .Annotation("Relational:ColumnOrder", 12);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "PendingCancellationAccountId",
            table: "BackgroundJobLibrarySyncJobQueues");
    }
}
