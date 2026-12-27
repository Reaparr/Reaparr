using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Reaparr.Data.Migrations;

/// <inheritdoc />
public partial class _20261227124056_AddLibrarySyncResumePending : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "ResumePending",
            table: "BackgroundJobLibrarySyncJobQueues",
            type: "INTEGER",
            nullable: false,
            defaultValue: false)
            .Annotation("Relational:ColumnOrder", 11);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "ResumePending",
            table: "BackgroundJobLibrarySyncJobQueues");
    }
}
