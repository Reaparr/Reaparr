import { headers, route } from '@fixtures';
import { DownloadPaths, PlexMediaPaths } from '@api-urls';
import { generatePlexMedia, generateResultDTO } from '@mock';
import { PlexMediaType } from '@dto';

describe('Mixed season and episode downloads', () => {
	for (const confirmEpisode of [true, false]) {
		it(confirmEpisode ? 'waits for approval even when the first season needs none' : 'creates directly when neither requested type needs confirmation', () => {
			cy.basePageSetup({
				seed: 196, plexServerCount: 1, plexMovieLibraryCount: 0, plexTvShowLibraryCount: 1,
				movieDownloadTask: 0, tvShowDownloadTask: 1, seasonDownloadTask: 2, episodeDownloadTask: 2,
				override: { settings: (settings) => {
					settings.confirmationSettings.askDownloadSeasonConfirmation = false;
					settings.confirmationSettings.askDownloadEpisodeConfirmation = confirmEpisode;
					return settings;
				} },
			}).then(({ plexLibraries, serverDownloadProgress }) => {
				const library = plexLibraries[0]!;
				const source = { plexServerId: library.plexServerId, plexLibraryId: library.id };
				const show = generatePlexMedia({
					config: { seed: 196, seasonCount: 2, episodeCount: 2 },
					partialData: { ...source, type: PlexMediaType.TvShow, id: 912 },
				});
				const season = show.children[0]!;
				const partial = show.children[1]!;
				const episode = partial.children[0]!;
				episode.title = 'Only this episode';
				cy.intercept('GET', PlexMediaPaths.getMediaDetailByIdEndpoint(show.id, { type: show.type }), { body: generateResultDTO(show), ...headers });
				const commands = [season, episode].map(({ type, id }) => ({
					...source, type, mediaIds: [id], qualities: [], selectionKind: null, keepCompletedInDownloadFolder: false,
				}));
				const expected = { downloadMedias: commands, destinationFolderPathId: null, customDestinationFolderPath: '' };
				const previews = [season, episode].map(({ id, type, title }) => ({ key: String(id), title, type, size: 1024, children: [], qualities: [] }));
				cy.intercept('POST', DownloadPaths.getDownloadPreviewEndpoint(), { body: generateResultDTO({ previews, totalSize: 2048, expanded: {} }), ...headers }).as('preview');
				const queued = serverDownloadProgress[0]!.downloads[0]!;
				queued.title = show.title;
				queued.children[1]!.children = [{ ...queued.children[1]!.children[0]!, title: episode.title }];
				let created = false;
				cy.intercept('GET', DownloadPaths.getAllDownloadTasksEndpoint(), (req) => {
					req.reply({ body: generateResultDTO({ downloads: created ? serverDownloadProgress : [], patchSequenceByServer: {} }), ...headers });
				}).as('queue');
				cy.intercept('POST', DownloadPaths.createDownloadTasksEndpoint(), (req) => {
					expect(created).to.equal(false);
					created = true;
					req.reply({ body: generateResultDTO({ movies: 0, tvShows: 1, seasons: 2, episodes: 3, musicArtists: 0, musicAlbums: 0, musicTracks: 0, photoFolders: 0, photoImages: 0, otherVideos: 0, total: 3 }), ...headers });
				}).as('create');

				cy.visit(route(`/tvshows/${library.id}/details/${show.id}`));
				cy.wait('@queue');
				cy.getCy(`media-list-child-checkbox-${season.id}`).click();
				cy.getCy(`media-list-child-checkbox-${partial.id}`).closest('.q-item').click();
				cy.contains('tr', episode.title).find('[role="checkbox"]').click();
				cy.getCy('media-list-root-total-selected-count').should('contain.text', '3');
				cy.getCy('media-overview-bar-download-button').filter(':visible').click();
				if (confirmEpisode) {
					cy.wait('@preview').its('request.body').should('deep.equal', expected);
					cy.getCy('download-confirmation-dialog').should('contain.text', episode.title);
					cy.getCy('download-confirmation-cancel').click();
					cy.getCy('download-confirmation-dialog').should('not.exist');
					cy.getCy('media-overview-bar-download-button').filter(':visible').click();
					cy.wait('@preview').its('request.body').should('deep.equal', expected);
					cy.then(() => expect(created).to.equal(false));
					cy.getCy('download-confirmation-submit').find('button').first().click();
				}
				cy.wait('@create').its('request.body').should('deep.equal', expected);
				cy.wait('@queue').its('response.body.value.downloads').should('deep.equal', serverDownloadProgress);
				cy.getCy('download-confirmation-dialog').should('not.exist');
				cy.get('@preview.all').should('have.length', confirmEpisode ? 2 : 0);
			});
		});
	}
});
