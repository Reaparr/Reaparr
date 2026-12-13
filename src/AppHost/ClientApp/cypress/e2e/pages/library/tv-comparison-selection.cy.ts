import { headers, route } from '@fixtures';
import { DownloadPaths, PlexMediaPaths } from '@api-urls';
import { generateResultDTO } from '@mock';
import { getPlexMediaComparisonStateId } from '@composables';
import { AudioQuality, PlexMediaComparisonState, PlexMediaType, VideoQuality, type PlexMediaComparisonDetailsRowDTO } from '@dto';

const comparisonRow = (title: string) => cy.contains('[data-cy^="media-comparison-details-title-"]', title).closest('tr');
const checkbox = (title: string) => comparisonRow(title).find('[role="checkbox"]');

describe('TV comparison selection', () => {
	it('previews the displayed sources and queues only the episode left after successive deselections', () => {
		cy.basePageSetup({
			seed: 192, plexServerCount: 3, plexMovieLibraryCount: 0, plexTvShowLibraryCount: 1,
			tvShowCount: 1, seasonCount: 1, episodeCount: 4, movieDownloadTask: 0,
			tvShowDownloadTask: 1, seasonDownloadTask: 1, episodeDownloadTask: 1,
			override: { plexServer: (servers) => servers.map((server, index) => ({ ...server, owned: index === 0 })) },
		}).then(({ mediaData, plexLibraries, serverDownloadProgress }) => {
			const show = mediaData[0]!.media[0]!;
			const state = PlexMediaComparisonState.PartialAndHigherQuality;
			show.comparisonId = getPlexMediaComparisonStateId(state);
			const episode = (id: number, title: string, source: number, upgrade = false): PlexMediaComparisonDetailsRowDTO => ({
				title, type: PlexMediaType.Episode, plexMediaId: id, children: [],
				plexLibraryId: plexLibraries[source]!.id, plexServerId: plexLibraries[source]!.plexServerId,
				state: upgrade ? PlexMediaComparisonState.HigherQuality : PlexMediaComparisonState.Missing,
				remoteQuality: VideoQuality.FullHD, ownedQuality: upgrade ? VideoQuality.HD : VideoQuality.None,
				remoteAudioQuality: AudioQuality.None, ownedAudioQuality: AudioQuality.None,
			});
			const episodes = [episode(81, 'First missing', 1), episode(82, 'Upgrade', 2, true), episode(83, 'Last missing', 1)];
			const season = { ...episodes[0]!, type: PlexMediaType.Season, plexMediaId: 80, title: 'Season 1', state, children: episodes };
			cy.intercept('GET', PlexMediaPaths.getMediaComparisonDetailsEndpoint(show.id, { type: show.type }), {
				body: generateResultDTO({ plexMediaId: show.id, type: show.type, state, rows: [season] }), ...headers,
			}).as('comparison');
			const expected = episodes.map(({ plexMediaId, plexServerId, plexLibraryId }) => ({
				type: PlexMediaType.Episode, mediaIds: [plexMediaId], plexServerId, plexLibraryId,
				qualities: [], selectionKind: null, keepCompletedInDownloadFolder: false,
			}));
			const previews = episodes.map(({ plexMediaId, title, type }) => ({ key: String(plexMediaId), title, type, children: [], size: 1024, qualities: [] }));
			cy.intercept('POST', DownloadPaths.getDownloadPreviewEndpoint(), (req) => {
				const visible = previews.filter((item) => req.body.downloadMedias.some((command: { mediaIds: number[] }) => command.mediaIds.includes(Number(item.key))));
				req.reply({ body: generateResultDTO({ previews: visible, totalSize: visible.length * 1024, expanded: {} }), ...headers });
			}).as('preview');
			const server = serverDownloadProgress[2]!;
			const queued = server.downloads[0]!.children[0]!.children[0]!;
			queued.title = 'Upgrade';
			let created = false;
			cy.intercept('GET', DownloadPaths.getAllDownloadTasksEndpoint(), (req) => {
				req.reply({ body: generateResultDTO({ downloads: created ? [server] : [], patchSequenceByServer: {} }), ...headers });
			}).as('queue');
			cy.intercept('POST', DownloadPaths.createDownloadTasksEndpoint(), (req) => {
				expect(created).to.equal(false);
				created = true;
				req.reply({ body: generateResultDTO({ movies: 0, tvShows: 1, seasons: 1, episodes: 1, musicArtists: 0, musicAlbums: 0, musicTracks: 0, photoFolders: 0, photoImages: 0, otherVideos: 0, total: 1 }), ...headers });
			}).as('create');

			cy.visit(route(`/tvshows/${show.plexLibraryId}`));
			cy.wait('@queue');
			cy.getCy(`comparison-chip-${state}`).filter(':visible').first().click();
			cy.wait('@comparison');
			comparisonRow('Season 1').find('[data-cy^="media-comparison-details-download-"]').click();
			cy.wait('@preview').its('request.body.downloadMedias').should('deep.equal', expected);
			cy.getCy('download-confirmation-dialog').should('contain.text', 'Upgrade').and('contain.text', 'Last missing');
			cy.getCy('download-confirmation-cancel').click();
			cy.getCy('download-confirmation-dialog').should('not.exist');
			comparisonRow('Season 1').find('button[data-pc-group-section="rowactionbutton"]').click();
			checkbox('Season 1').click();
			checkbox('First missing').click();
			checkbox('Season 1').should('have.attr', 'aria-checked', 'mixed');
			cy.getCy('media-comparison-details-dialog-download-button').click();
			cy.wait('@preview').its('request.body.downloadMedias').should('deep.equal', [expected[1], expected[2]]);
			cy.getCy('download-confirmation-dialog').should('contain.text', 'Upgrade').and('contain.text', 'Last missing').and('not.contain.text', 'First missing');
			cy.getCy('download-confirmation-cancel').click();
			cy.getCy('download-confirmation-dialog').should('not.exist');
			checkbox('Last missing').click();
			checkbox('First missing').should('have.attr', 'aria-checked', 'false');
			checkbox('Upgrade').should('have.attr', 'aria-checked', 'true');
			cy.getCy('media-comparison-details-dialog-download-button').click();
			const request = { downloadMedias: [expected[1]], destinationFolderPathId: null, customDestinationFolderPath: '' };
			cy.wait('@preview').its('request.body').should('deep.equal', request);
			cy.getCy('download-confirmation-dialog').should('contain.text', 'Upgrade').and('not.contain.text', 'missing');
			cy.then(() => expect(created).to.equal(false));
			cy.getCy('download-confirmation-submit').find('button').first().click();
			cy.wait('@create').its('request.body').should('deep.equal', request);
			cy.wait('@queue').its('response.body.value.downloads').should('deep.equal', [server]);
			cy.getCy('download-confirmation-dialog').should('not.exist');
		});
	});

	it('keeps the Downloads show and season partial until their last selected episode is cleared', () => {
		cy.basePageSetup({
			seed: 193, plexServerCount: 1, movieDownloadTask: 0, tvShowDownloadTask: 1, seasonDownloadTask: 1, episodeDownloadTask: 2,
		}).then(({ serverDownloadProgress }) => {
			const show = serverDownloadProgress[0]!.downloads[0]!;
			const season = show.children[0]!;
			const taskRow = (id: string) => cy.getCy(`column-title-${id}`).closest('tr');
			const selection = (id: string) => taskRow(id).find('[role="checkbox"]');
			cy.visit(route('/downloads'));
			selection(show.id).click();
			for (const parent of [show, season]) taskRow(parent.id).find('button[data-pc-group-section="rowactionbutton"]').click();
			selection(season.children[0]!.id).click();
			for (const parent of [show, season]) selection(parent.id).should('have.attr', 'aria-checked', 'mixed');
			selection(season.children[1]!.id).should('have.attr', 'aria-checked', 'true').click();
			for (const task of [show, season, ...season.children]) selection(task.id).should('have.attr', 'aria-checked', 'false');
		});
	});
});
