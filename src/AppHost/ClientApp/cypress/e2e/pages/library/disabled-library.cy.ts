import { headers, route } from '@fixtures';
import { PlexLibraryPaths, SettingsPaths } from '@api-urls';
import { generatePlexMediaStatisticsDTO, generateResultDTO, generateSupportedSorts } from '@mock';
import { PlexMediaType, ViewMode } from '@dto';

describe('Disabled library overview', () => {
	for (const home of [false, true]) {
		it(`keeps the selection and next search scoped to ${home ? 'Home' : 'the open library'} after disabling another library`, () => {
			cy.basePageSetup({
				seed: 201, plexServerCount: 1, plexMovieLibraryCount: 2, plexTvShowLibraryCount: 0,
				movieCount: 1, movieDownloadTask: 0, tvShowDownloadTask: 0,
				override: { settings: (settings) => {
					settings.displaySettings.allOverviewViewMode = PlexMediaType.Movie;
					settings.displaySettings.movieViewMode = ViewMode.Table;
					settings.generalSettings.hideMediaFromOwnedServers = false;
					settings.generalSettings.hideMediaFromOfflineServers = false;
					return settings;
				} },
			}).then(({ plexLibraries, mediaData }) => {
				const active = plexLibraries[0]!;
				const other = plexLibraries[1]!;
				const rows = mediaData.map(({ media }, i) => ({ ...media[0]!, title: i ? 'Removed movie' : 'Retained movie', sortIndex: i + 1 }));
				cy.intercept('GET', PlexLibraryPaths.getAllPlexLibrariesEndpoint(), (req) => req.reply({ body: generateResultDTO(plexLibraries), ...headers }));
				cy.intercept('PUT', PlexLibraryPaths.setLibraryEnabledEndpoint(other.id), (req) => {
					expect(req.body).to.deep.equal({ isEnabled: false });
					other.isEnabled = false;
					other.syncedAt = null;
					req.reply({ body: generateResultDTO(other), ...headers });
				}).as('disable');
				cy.intercept({ method: 'GET', pathname: '/api/PlexLibrary/0/metadata' }, (req) => req.reply({ body: generateResultDTO({
					mediaCount: other.isEnabled ? 2 : 1, countries: [], countryCount: 0, genres: [], genreCount: 0, roles: [], roleCount: 0,
					qualities: [], qualityCount: 0, supportedSorts: generateSupportedSorts(PlexMediaType.Movie),
				}), ...headers }));
				cy.intercept({ method: 'GET', pathname: '/api/PlexLibrary/0/metadata-filter' }, { body: generateResultDTO({ countries: [], genres: [], roles: [], qualities: [] }), ...headers });
				cy.intercept({ method: 'GET', pathname: '/api/PlexMedia' }, (req) => {
					expect(req.query.plexLibraryId).to.equal(home ? undefined : String(active.id));
					const visible = rows.filter((row) => row.plexLibraryId === active.id || (home && other.isEnabled));
					req.alias = req.query.q ? 'search' : 'rows';
					req.reply({ body: generateResultDTO(generatePlexMediaStatisticsDTO(visible)), ...headers });
				});

				cy.visit(route(home ? '/' : `/movies/${active.id}`));
				cy.wait('@rows');
				cy.getCy('media-table-row-0').should('contain.text', 'Retained movie').find('[role="checkbox"]').click();
				if (home) cy.getCy('media-table-row-1').should('contain.text', 'Removed movie');
				cy.getCy('server-dialog-0').filter(':visible').first().click();
				cy.getCy('server-dialog-tab-4').click();
				cy.getCy(`library-toggle-${other.id}`).should('have.attr', 'aria-checked', 'true').click();
				cy.wait('@disable').its('response.statusCode').should('eq', 200);
				cy.getCy(`library-toggle-${other.id}`).should('have.attr', 'aria-checked', 'false');
				cy.getCy('server-dialog-close-btn').click();
				if (home) cy.wait('@rows').its('response.body.value.totalCount').should('eq', 1);
				cy.getCy('media-table-row-1').should('not.exist');
				cy.getCy('media-table-row-0').find('[role="checkbox"]').should('have.attr', 'aria-checked', 'true');
				cy.get('.media-overview-search input:visible').type('Retained');
				cy.wait('@search').its('request.query.q').should('eq', 'Retained');
				cy.getCy('media-table-row-0').should('contain.text', 'Retained movie');
			});
		});
	}
	it('honors masking after direct navigation and enables the masked library by ID', () => {
		cy.basePageSetup({
			seed: 195, plexServerCount: 1, plexMovieLibraryCount: 2, plexTvShowLibraryCount: 0,
			movieCount: 1, movieDownloadTask: 0, tvShowDownloadTask: 0,
		}).then(({ plexLibraries, settings }) => {
			const library = { ...plexLibraries[1]!, title: 'Private collection', isEnabled: false };
			cy.intercept('GET', SettingsPaths.getUserSettingsEndpoint(), (req) => req.reply({ body: generateResultDTO(settings), ...headers }));
			cy.intercept('GET', PlexLibraryPaths.getAllPlexLibrariesEndpoint(), (req) => {
				req.reply({ body: generateResultDTO([plexLibraries[0], library].filter((item) => item?.isEnabled)), ...headers });
			});
			cy.intercept('GET', PlexLibraryPaths.getPlexLibraryByIdEndpoint(library.id), (req) => {
				req.reply({ body: generateResultDTO(library), ...headers });
			}).as('library');
			cy.intercept('PUT', PlexLibraryPaths.setLibraryEnabledEndpoint(library.id), (req) => {
				expect(req.body).to.deep.equal({ isEnabled: true });
				library.isEnabled = true;
				req.reply({ body: generateResultDTO(library), ...headers });
			}).as('enableLibrary');

			cy.visit(route(`/movies/${library.id}`));
			cy.wait('@library');
			cy.getCy('media-overview-disabled-library').should('be.visible').and('contain.text', library.title);
			cy.then(() => {
				settings.debugSettings.maskLibraryNames = true;
			});
			cy.reload();
			cy.wait('@library');
			cy.getCy('media-overview-library-title').should('have.text', '**MASKED**');
			cy.getCy('media-overview-disabled-library').should('contain.text', '"**MASKED**" is disabled').and('not.contain.text', library.title);
			cy.getCy('media-overview-disabled-library').contains('button', 'Enable library').click();
			cy.wait('@enableLibrary').its('response.statusCode').should('eq', 200);
			cy.wait('@library').its('response.body.value.isEnabled').should('eq', true);
			cy.getCy('media-overview-disabled-library').should('not.exist');
			cy.getCy('poster-table').should('be.visible');
		});
	});
});
