import { headers, route } from '@fixtures';
import { generatePlexMediaSlims, generatePlexMediaStatisticsDTO, generateResultDTO, generateSupportedSorts } from '@mock';
import { PlexMediaType, ViewMode } from '@dto';

describe('Home movie range selection', () => {
	it('includes both endpoints across pages and submits each movie under its own library', () => {
		cy.basePageSetup({
			seed: 45046, plexServerCount: 2, plexMovieLibraryCount: 1, plexTvShowLibraryCount: 0,
			movieCount: 1, tvShowCount: 0, firstTimeSetup: false,
			override: { settings: (settings) => {
				settings.generalSettings.hideMediaFromOwnedServers = false;
				settings.generalSettings.hideMediaFromOfflineServers = false;
				settings.displaySettings.allOverviewViewMode = PlexMediaType.Movie;
				settings.displaySettings.movieViewMode = ViewMode.Table;
				return settings;
			} },
		}).then(({ config, plexServers, plexLibraries }) => {
			const libraries = plexServers.map((server) => plexLibraries.find((library) => library.plexServerId === server.id)!);
			const movies = generatePlexMediaSlims({ config: { ...config, movieCount: 105 }, partialData: { type: PlexMediaType.Movie, plexServerId: libraries[0]!.plexServerId, plexLibraryId: libraries[0]!.id } }).map((row, i) => ({
				...row, id: i + 1, sortIndex: i + 1, plexLibraryId: libraries[i % 2]!.id, plexServerId: libraries[i % 2]!.plexServerId,
			}));
			cy.intercept({ method: 'GET', pathname: '/api/PlexLibrary/0/metadata' }, { body: generateResultDTO({ mediaCount: movies.length, genres: [], genreCount: 0, countries: [], countryCount: 0, roles: [], roleCount: 0, qualities: [], qualityCount: 0, supportedSorts: generateSupportedSorts(PlexMediaType.Movie) }), ...headers });
			cy.intercept({ method: 'GET', pathname: '/api/PlexMedia' }, (request) => {
				const page = Number(request.query.page);
				const size = Number(request.query.size);
				const stats = generatePlexMediaStatisticsDTO(movies.slice((page - 1) * size, page * size));
				request.alias = `moviesPage${page}`;
				request.reply({ body: generateResultDTO({ ...stats, page, pageSize: size, totalCount: movies.length, mediaCount: movies.length, queryHash: 'range' }), ...headers });
			});
			cy.intercept('POST', '**/api/Download/preview', { body: generateResultDTO({ previews: [{ key: 'range', title: 'Movies', size: 100, type: PlexMediaType.Movie, children: [], qualities: [] }], totalSize: 100, expanded: {} }), ...headers }).as('preview');
			cy.intercept('POST', '**/api/Download/create', { body: generateResultDTO({ movies: 3, total: 3 }), ...headers }).as('create');
			cy.visit(route('/'));
			cy.wait('@moviesPage1');
			cy.getCy('media-overview-bar-selection-button').filter(':visible').click();
			cy.get('.media-selection-content input[type=number]').eq(0).clear().type('100');
			cy.get('.media-selection-content input[type=number]').eq(1).clear().type('102');
			cy.getCy('apply-media-selection-range').click();
			cy.wait('@moviesPage2');
			cy.getCy('media-overview-bar-download-button').filter(':visible').click();
			const expected = [1, 0].map((index) => ({ plexServerId: libraries[index]!.plexServerId, plexLibraryId: libraries[index]!.id, mediaIds: index === 1 ? [100, 102] : [101], type: PlexMediaType.Movie, qualities: [], selectionKind: null, keepCompletedInDownloadFolder: false }));
			cy.wait('@preview').its('request.body.downloadMedias').should('deep.equal', expected);
			cy.getCy('download-confirmation-submit').find('button').first().click();
			cy.wait('@create').its('request.body.downloadMedias').should('deep.equal', expected);
		});
	});
});
