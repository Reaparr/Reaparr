import { headers, route } from '@fixtures';
import { DownloadPaths, PlexMediaPaths } from '@api-urls';
import { generatePlexMedia, generateResultDTO } from '@mock';
import { AudioQuality, PlexMediaType, VideoQuality, type DownloadPreviewRequest } from '@dto';

describe('Automatic row version selection', () => {
	for (const type of [PlexMediaType.Movie, PlexMediaType.Episode]) {
		it(`leaves ${type} row and checkbox downloads automatic when the first displayed version is lower`, () => {
			const movie = type === PlexMediaType.Movie;
			cy.basePageSetup({
				seed: 197, plexServerCount: 1, plexMovieLibraryCount: movie ? 1 : 0, plexTvShowLibraryCount: movie ? 0 : 1,
				movieCount: movie ? 1 : 0, movieDownloadTask: movie ? 1 : 0, tvShowDownloadTask: movie ? 0 : 1, seasonDownloadTask: 1, episodeDownloadTask: 1,
			}).then(({ mediaData, plexLibraries, serverDownloadProgress }) => {
				const library = plexLibraries[0]!;
				const source = { plexServerId: library.plexServerId, plexLibraryId: library.id };
				const show = generatePlexMedia({
					config: { seed: 197, seasonCount: 1, episodeCount: 2 },
					partialData: { ...source, type: PlexMediaType.TvShow, id: 915 },
				});
				const season = show.children[0]!;
				const item = movie ? mediaData[0]!.media[0]! : season.children[0]!;
				item.title = 'Two versions';
				item.qualities = [VideoQuality.HD, VideoQuality.UHD_4K].map((videoQuality, index) => ({
					mediaId: item.id, dataId: 81 + index, mediaDataType: type, videoQuality, audioQuality: AudioQuality.None,
				}));
				if (!movie) cy.intercept('GET', PlexMediaPaths.getMediaDetailByIdEndpoint(show.id, { type: show.type }), { body: generateResultDTO(show), ...headers });
				const automatic = { ...source, type, mediaIds: [item.id], qualities: [], selectionKind: null, keepCompletedInDownloadFolder: false };
				const expected = { downloadMedias: [automatic], destinationFolderPathId: null, customDestinationFolderPath: '' };
				cy.intercept('POST', DownloadPaths.getDownloadPreviewEndpoint(), (req) => {
					const choice = (req.body as DownloadPreviewRequest).downloadMedias[0]!.qualities[0] ?? item.qualities[1]!;
					const preview = { key: String(choice.dataId), title: item.title, type, qualities: [choice], size: 1024, children: [] };
					req.reply({ body: generateResultDTO({ previews: [preview], totalSize: preview.size, expanded: {} }), ...headers });
				}).as('preview');
				let created = false;
				cy.intercept('GET', DownloadPaths.getAllDownloadTasksEndpoint(), (req) => {
					req.reply({ body: generateResultDTO({ downloads: created ? serverDownloadProgress : [], patchSequenceByServer: {} }), ...headers });
				}).as('queue');
				cy.intercept('POST', DownloadPaths.createDownloadTasksEndpoint(), (req) => {
					expect(created).to.equal(false);
					created = true;
					req.reply({ body: generateResultDTO({ movies: movie ? 1 : 0, tvShows: 0, seasons: 0, episodes: movie ? 0 : 1, musicArtists: 0, musicAlbums: 0, musicTracks: 0, photoFolders: 0, photoImages: 0, otherVideos: 0, total: 1 }), ...headers });
				}).as('create');

				cy.visit(route(movie ? `/movies/${library.id}` : `/tvshows/${library.id}/details/${show.id}`));
				cy.wait('@queue');
				if (movie) {
					cy.get('.media-poster-quality-bar .hover-expand-chip').first().click();
					cy.wait('@preview').its('request.body.downloadMedias').should('deep.equal', [{ ...automatic, qualities: [item.qualities[0]] }]);
					cy.getCy('column-title-81').should('be.visible');
					cy.getCy('download-confirmation-cancel').click();
					cy.getCy('download-confirmation-dialog').should('not.exist');
					cy.getCy('change-view-mode-btn').filter(':visible').first().click();
					cy.getCy('view-mode-table-btn').click();
					cy.getCy('media-table-row-0').find('[role="checkbox"]').click();
				} else {
					cy.getCy(`media-list-child-checkbox-${season.id}`).closest('.q-item').click();
					cy.contains('tr', item.title).find('[role="checkbox"]').click();
				}
				cy.getCy('media-overview-bar-download-button').filter(':visible').click();
				cy.wait('@preview').its('request.body').should('deep.equal', expected);
				cy.getCy('column-title-82').should('be.visible');
				cy.getCy('download-confirmation-cancel').click();
				cy.getCy('download-confirmation-dialog').should('not.exist');
				if (movie) cy.getCy('media-table-row-0').find('button').click();
				else cy.contains('tr', item.title).find('button[aria-label="Download"]').click();
				cy.wait('@preview').its('request.body').should('deep.equal', expected);
				cy.getCy('column-title-82').should('be.visible');
				cy.then(() => expect(created).to.equal(false));
				cy.getCy('download-confirmation-submit').find('button').first().click();
				cy.wait('@create').its('request.body').should('deep.equal', expected);
				cy.wait('@queue').its('response.body.value.downloads').should('deep.equal', serverDownloadProgress);
				cy.getCy('download-confirmation-dialog').should('not.exist');
			});
		});
	}
});
