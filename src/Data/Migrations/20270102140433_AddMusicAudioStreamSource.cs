using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Reaparr.Data.Migrations;

/// <inheritdoc />
public partial class _20270102140433_AddMusicAudioStreamSource : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "AudioBitrateMode",
            table: "PlexMusicTrackData",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "AudioFormat",
            table: "PlexMusicTrackData",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "AudioStreamDefault",
            table: "PlexMusicTrackData",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "AudioStreamId",
            table: "PlexMusicTrackData",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "AudioStreamIndex",
            table: "PlexMusicTrackData",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "AudioStreamSelected",
            table: "PlexMusicTrackData",
            type: "INTEGER",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "AudioBitrateMode",
            table: "PlexMusicTrackData");

        migrationBuilder.DropColumn(
            name: "AudioFormat",
            table: "PlexMusicTrackData");

        migrationBuilder.DropColumn(
            name: "AudioStreamDefault",
            table: "PlexMusicTrackData");

        migrationBuilder.DropColumn(
            name: "AudioStreamId",
            table: "PlexMusicTrackData");

        migrationBuilder.DropColumn(
            name: "AudioStreamIndex",
            table: "PlexMusicTrackData");

        migrationBuilder.DropColumn(
            name: "AudioStreamSelected",
            table: "PlexMusicTrackData");
    }
}
