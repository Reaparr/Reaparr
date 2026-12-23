namespace Reaparr.Data;

public class PlexLibraryConfiguration : IEntityTypeConfiguration<PlexLibrary>
{
    public void Configure(EntityTypeBuilder<PlexLibrary> builder)
    {
        builder
            .HasQueryFilter(nameof(PlexLibrary.IsEnabled), x => x.IsEnabled)
            .HasQueryFilter(nameof(PlexServer.DeletionState), x =>
                x.PlexServer!.DeletionState == PlexServerDeletionState.Active
            );

        builder
            .Property(e => e.Type)
            .HasMaxLength(50)
            .HasConversion(x => x.ToPlexMediaTypeString(), x => x.ToPlexMediaType())
            .IsUnicode(false);

        builder
            .HasOne(x => x.PlexServer)
            .WithMany(x => x.PlexLibraries)
            .HasForeignKey(x => x.PlexServerId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasMany(x => x.Movies)
            .WithOne(x => x.PlexLibrary)
            .HasForeignKey(x => x.PlexLibraryId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasMany(x => x.TvShows)
            .WithOne(x => x.PlexLibrary)
            .HasForeignKey(x => x.PlexLibraryId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasMany(x => x.PlexAccountLibraries)
            .WithOne(x => x.PlexLibrary)
            .HasForeignKey(x => x.PlexLibraryId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne(x => x.DefaultDestination)
            .WithMany(x => x.PlexLibraries)
            .HasForeignKey(x => x.DefaultDestinationId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.Property(x => x.IsEnabled).HasDefaultValue(true);

        builder.HasIndex(x => new { x.PlexServerId, x.Uuid }).IsUnique();

        builder.Property(c => c.Title).UseCollation(OrderByNaturalExtensions.CollationName);

        builder
            .Property(c => c.MediaCount)
            .HasComputedColumnSql(
                $"CASE WHEN Type = '{PlexMediaType.Movie.ToPlexMediaTypeString()}' THEN {nameof(PlexLibrary.MovieCount)} "
                    + $"WHEN Type = '{PlexMediaType.TvShow.ToPlexMediaTypeString()}' THEN {nameof(PlexLibrary.TvShowCount)} "
                    + $"WHEN Type = '{PlexMediaType.MusicArtist.ToPlexMediaTypeString()}' THEN {nameof(PlexLibrary.MusicArtistCount)} "
                    + $"WHEN Type = '{PlexMediaType.PhotoAlbum.ToPlexMediaTypeString()}' THEN {nameof(PlexLibrary.PhotoAlbumCount)} "
                    + $"WHEN Type = '{PlexMediaType.OtherVideos.ToPlexMediaTypeString()}' THEN {nameof(PlexLibrary.OtherVideoCount)} ELSE -1 END"
            );

        builder
            .HasMany(x => x.Actors)
            .WithMany(x => x.PlexLibraries)
            .UsingEntity<PlexLibraryActors>(
                l => l.HasOne<PlexActor>().WithMany().HasForeignKey(e => e.PlexActorId),
                r => r.HasOne<PlexLibrary>().WithMany().HasForeignKey(e => e.PlexLibraryId)
            );

        builder
            .HasMany(x => x.GenresVideo)
            .WithMany(x => x.PlexLibraries)
            .UsingEntity<PlexLibraryGenresVideo>(
                l => l.HasOne<PlexGenreVideo>().WithMany().HasForeignKey(e => e.PlexGenreId),
                r => r.HasOne<PlexLibrary>().WithMany().HasForeignKey(e => e.PlexLibraryId)
            );

        builder
            .HasMany(x => x.GenresAudio)
            .WithMany(x => x.PlexLibraries)
            .UsingEntity<PlexLibraryGenresAudio>(
                l => l.HasOne<PlexGenreAudio>().WithMany().HasForeignKey(e => e.PlexGenreId),
                r => r.HasOne<PlexLibrary>().WithMany().HasForeignKey(e => e.PlexLibraryId)
            );

        builder
            .HasMany(x => x.Countries)
            .WithMany(x => x.PlexLibraries)
            .UsingEntity<PlexLibraryCountries>(
                l => l.HasOne<PlexCountry>().WithMany().HasForeignKey(e => e.PlexCountryId),
                r => r.HasOne<PlexLibrary>().WithMany().HasForeignKey(e => e.PlexLibraryId)
            );
    }
}
