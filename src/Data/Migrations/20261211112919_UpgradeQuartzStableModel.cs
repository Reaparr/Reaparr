using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Reaparr.Data.Migrations;

/// <inheritdoc />
public partial class _20261211112919_UpgradeQuartzStableModel : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<long>(
            name: "OCCURRENCE_TIME",
            table: "QRTZ_FIRED_TRIGGERS",
            type: "BIGINT",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "RETRY_ATTEMPT",
            table: "QRTZ_FIRED_TRIGGERS",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "DUE_TIME",
            table: "QRTZ_EXECUTION_HISTORY",
            type: "BIGINT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "EXCEPTION_TYPE",
            table: "QRTZ_EXECUTION_HISTORY",
            type: "NVARCHAR(200)",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "FAILED_ITEM_COUNT",
            table: "QRTZ_EXECUTION_HISTORY",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ITEMS",
            table: "QRTZ_EXECUTION_HISTORY",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "ITEM_COUNT",
            table: "QRTZ_EXECUTION_HISTORY",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "ORIGIN",
            table: "QRTZ_EXECUTION_HISTORY",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "REQUESTED_BY",
            table: "QRTZ_EXECUTION_HISTORY",
            type: "NVARCHAR(200)",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "START_DELAY",
            table: "QRTZ_EXECUTION_HISTORY",
            type: "BIGINT",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "QRTZ_TRIGGER_STATUS",
            columns: table => new
            {
                SCHED_NAME = table.Column<string>(type: "NVARCHAR(120)", nullable: false),
                TRIGGER_GROUP = table.Column<string>(type: "NVARCHAR(150)", nullable: false),
                TRIGGER_NAME = table.Column<string>(type: "NVARCHAR(150)", nullable: false),
                CONSECUTIVE_FAILURES = table.Column<long>(type: "INTEGER", nullable: false, defaultValue: 0L),
                FAILURE_COUNT = table.Column<long>(type: "BIGINT", nullable: false, defaultValue: 0L),
                FIRST_FIRED_TIME = table.Column<long>(type: "BIGINT", nullable: false),
                LAST_ENTRY_ID = table.Column<string>(type: "NVARCHAR(140)", nullable: true),
                LAST_FAILURE_MESSAGE = table.Column<string>(type: "NVARCHAR(1000)", nullable: true),
                LAST_FAILURE_TIME = table.Column<long>(type: "BIGINT", nullable: true),
                LAST_FIRED_TIME = table.Column<long>(type: "BIGINT", nullable: false),
                LAST_INSTANCE_NAME = table.Column<string>(type: "NVARCHAR(200)", nullable: false),
                LAST_RESULT = table.Column<long>(type: "INTEGER", nullable: false),
                LAST_RUN_TIME = table.Column<long>(type: "BIGINT", nullable: false),
                LAST_SUCCESS_TIME = table.Column<long>(type: "BIGINT", nullable: true),
                LAST_SUMMARY = table.Column<string>(type: "NVARCHAR(1000)", nullable: true),
                RUN_COUNT = table.Column<long>(type: "BIGINT", nullable: false, defaultValue: 0L)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_QRTZ_TRIGGER_STATUS", x => new { x.SCHED_NAME, x.TRIGGER_GROUP, x.TRIGGER_NAME });
            });

        migrationBuilder.CreateIndex(
            name: "IDX_QRTZ_MH_TRIG_TIME",
            table: "QRTZ_MISFIRE_HISTORY",
            columns: new[] { "SCHED_NAME", "TRIGGER_GROUP", "TRIGGER_NAME", "MISFIRE_TIME" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "QRTZ_TRIGGER_STATUS");

        migrationBuilder.DropIndex(
            name: "IDX_QRTZ_MH_TRIG_TIME",
            table: "QRTZ_MISFIRE_HISTORY");

        migrationBuilder.DropColumn(
            name: "OCCURRENCE_TIME",
            table: "QRTZ_FIRED_TRIGGERS");

        migrationBuilder.DropColumn(
            name: "RETRY_ATTEMPT",
            table: "QRTZ_FIRED_TRIGGERS");

        migrationBuilder.DropColumn(
            name: "DUE_TIME",
            table: "QRTZ_EXECUTION_HISTORY");

        migrationBuilder.DropColumn(
            name: "EXCEPTION_TYPE",
            table: "QRTZ_EXECUTION_HISTORY");

        migrationBuilder.DropColumn(
            name: "FAILED_ITEM_COUNT",
            table: "QRTZ_EXECUTION_HISTORY");

        migrationBuilder.DropColumn(
            name: "ITEMS",
            table: "QRTZ_EXECUTION_HISTORY");

        migrationBuilder.DropColumn(
            name: "ITEM_COUNT",
            table: "QRTZ_EXECUTION_HISTORY");

        migrationBuilder.DropColumn(
            name: "ORIGIN",
            table: "QRTZ_EXECUTION_HISTORY");

        migrationBuilder.DropColumn(
            name: "REQUESTED_BY",
            table: "QRTZ_EXECUTION_HISTORY");

        migrationBuilder.DropColumn(
            name: "START_DELAY",
            table: "QRTZ_EXECUTION_HISTORY");
    }
}
