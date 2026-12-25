import { headers, route } from '@fixtures';
import { generatePlexMediaSlims, generatePlexMediaStatisticsDTO, generateResultDTO, generateSupportedSorts } from '@mock';
import { MediaMetaDataTypes } from '@enums';
import { PlexMediaType, ViewMode, type PlexMediaMetadataDTO } from '@dto';
import { PlexLibraryPaths, PlexMediaPaths, SettingsPaths } from '@api-urls';

const genres = [
	{ id: 11, name: 'Owned-library genre' },
	{ id: 22, name: 'Offline-library genre' },
	{ id: 33, name: 'Visible-library genre' },
];

function visibleGenres(query: Record<string, unknown>) {
	return genres.filter((genre) => !(genre.id === 11 && query.filterOwnedMedia === 'true')
		&& !(genre.id === 22 && query.filterOfflineMedia === 'true'));
}

function setupVisibilityFixture(roles = [{ id: 11, name: 'Ada' }, { id: 33, name: 'Zoe' }]) {
	cy.intercept('**/api/**', (request) => {
		throw new Error(`Unmocked API request: ${request.method} ${request.url}`);
	});
	cy.basePageSetup({
		seed: 45045, plexServerCount: 3, plexMovieLibraryCount: 1, plexTvShowLibraryCount: 0,
		movieCount: 1, tvShowCount: 0, firstTimeSetup: false,
		override: {
			settings: (settings) => {
				settings.generalSettings.hideMediaFromOwnedServers = false;
				settings.generalSettings.hideMediaFromOfflineServers = false;
				settings.displaySettings.allOverviewViewMode = PlexMediaType.Movie;
				settings.displaySettings.movieViewMode = ViewMode.Table;
				settings.displaySettings.musicArtistViewMode = ViewMode.Table;
				return settings;
			},
		},
	}).then(({ config, plexServers, plexLibraries, settings }) => {
		let persistedSettings = settings;
		cy.intercept('PUT', SettingsPaths.updateUserSettingsEndpoint(), (request) => {
			persistedSettings = request.body;
			const general = persistedSettings.generalSettings;
			request.alias = `scopeSettings-${general.hideMediaFromOwnedServers}-${general.hideMediaFromOfflineServers}`;
			request.reply({ statusCode: 200, body: generateResultDTO(persistedSettings), ...headers });
		});
		cy.intercept('GET', SettingsPaths.getUserSettingsEndpoint(), (request) => {
			request.alias = 'readPersistedSettings';
			request.reply({ statusCode: 200, body: generateResultDTO(persistedSettings), ...headers });
		});
		const movies = generatePlexMediaSlims({
			config: { ...config, movieCount: 3 },
			partialData: { type: PlexMediaType.Movie, plexServerId: plexServers[0]!.id, plexLibraryId: plexLibraries[0]!.id },
		})
			.map((movie, index) => ({ ...movie, id: genres[index]!.id, title: `${genres[index]!.name} movie`,
				plexServerId: plexServers[index]!.id,
				plexLibraryId: plexLibraries.find((library) => library.plexServerId === plexServers[index]!.id)!.id,
				sortIndex: index + 1, hasThumb: false }));
		cy.intercept({ method: 'GET', pathname: '/api/PlexLibrary/0/metadata' }, (request) => {
			const deferred = request.query.excludeRoles === 'true';
			request.alias = deferred ? `scopeMetadata-${request.query.filterOwnedMedia}-${request.query.filterOfflineMedia}` : 'roles';
			const available = request.query.mediaType === PlexMediaType.MusicArtist
				? [{ id: 11, name: 'Jazz' }, { id: 22, name: 'Rock' }]
				: visibleGenres(request.query);
			const metadata: PlexMediaMetadataDTO = {
				mediaCount: available.length, genres: available, genreCount: available.length,
				countries: [{ id: 11, name: 'France' }, { id: 33, name: 'Poland' }], countryCount: 2,
				roles: deferred ? [] : roles, roleCount: roles.length, qualities: [], qualityCount: 0,
				supportedSorts: generateSupportedSorts(request.query.mediaType as PlexMediaType),
			};
			request.reply({ statusCode: 200, body: generateResultDTO(metadata), ...headers });
		});
		cy.intercept({ method: 'GET', pathname: '/api/PlexLibrary/0/metadata-filter' }, (request) => {
			request.alias = `scopeFilter-${request.query.filterOwnedMedia}-${request.query.filterOfflineMedia}`;
			request.reply({ statusCode: 200,
				body: generateResultDTO({ genres: visibleGenres(request.query).map((genre) => genre.id), countries: [11, 33], roles: [], qualities: [], audioLanguages: ['eng', 'nld'], subtitleLanguages: ['eng', 'nld'] }),
				...headers });
		});
		cy.intercept({ method: 'GET', pathname: '/api/PlexMedia' }, (request) => {
			request.alias = `scopeMedia-${request.query.filterOwnedMedia}-${request.query.filterOfflineMedia}`;
			if (request.query.mediaType === PlexMediaType.MusicArtist) {
				const artists = movies.slice(0, 2).map((item, index) => ({
					...item, type: PlexMediaType.MusicArtist, title: index === 0 ? 'Jazz artist' : 'Rock artist',
				}));
				const matches = artists.filter((item) => !request.query.genreId || item.id === Number(request.query.genreId));
				request.reply({ statusCode: 200, body: generateResultDTO(generatePlexMediaStatisticsDTO(matches)), ...headers });
				return;
			}
			const availableIds = visibleGenres(request.query).map((genre) => genre.id);
			const { audioLanguage, subtitleLanguage } = request.query;
			const selectedMovies = movies.filter((movie) => availableIds.includes(movie.id)
				&& (!audioLanguage || movie.id !== 11) && (!subtitleLanguage || movie.id !== 22));
			const statistics = generatePlexMediaStatisticsDTO(selectedMovies);
			statistics.page = 1;
			statistics.pageSize = 100;
			statistics.queryHash = `visibility-${request.query.filterOwnedMedia}-${request.query.filterOfflineMedia}-${audioLanguage}-${subtitleLanguage}`;
			statistics.totalCount = selectedMovies.length;
			request.reply({ statusCode: 200, body: generateResultDTO(statistics), ...headers });
		});
	});
}

describe('All-media metadata visibility', () => {
	for (const type of [PlexMediaType.TvShow, PlexMediaType.OtherVideos]) {
		it(`shows language controls while All ${type} metadata is loading and filters by the chosen language`, () => {
			const { promise: metadataReady, resolve: releaseMetadata } = Promise.withResolvers<string[]>();
			cy.basePageSetup({
				seed: 589, plexServerCount: 1, plexMovieLibraryCount: 1, movieCount: 2, firstTimeSetup: false,
				override: {
					settings: (settings) => {
						settings.displaySettings.allOverviewViewMode = type;
						settings.generalSettings.hideMediaFromOwnedServers = true;
						settings.generalSettings.hideMediaFromOfflineServers = true;
						return settings;
					},
				},
			}).then(({ mediaData }) => {
				const items = mediaData[0]!.media.slice(0, 2).map((item, index) => ({
					...item, type, hasThumb: false, title: `Title ${index}`, sortIndex: index + 1,
				}));
				cy.intercept({ method: 'GET', pathname: '/api/PlexLibrary/0/metadata' }, async (request) => {
					expect(request.query.excludeRoles).to.equal('true');
					await metadataReady;
					request.reply({ body: generateResultDTO({ mediaCount: 2, supportedSorts: generateSupportedSorts(type),
						genres: [], roles: [], qualities: [], countries: [], genreCount: 0, roleCount: 0, qualityCount: 0, countryCount: 0 }) });
				});
				cy.intercept({ method: 'GET', pathname: '/api/PlexLibrary/0/metadata-filter' }, async (request) => {
					expect(request.query).to.include({ mediaType: type, filterOwnedMedia: 'true', filterOfflineMedia: 'true' });
					const subtitleLanguages = await metadataReady;
					request.reply({ body: generateResultDTO({ countries: [], roles: [], qualities: [], genres: [], audioLanguages: ['eng'], subtitleLanguages }) });
				});
				cy.intercept({ method: 'GET', pathname: '/api/PlexMedia' }, (request) => {
					const filtered = request.query.subtitleLanguage === 'nld';
					const result = generatePlexMediaStatisticsDTO(filtered ? items.slice(1) : items);
					if (type === PlexMediaType.TvShow) {
						result.totalSeasonCount = 20;
						result.totalEpisodeCount = 277;
						result.seasonCount = filtered ? 11 : 20;
						result.episodeCount = filtered ? 151 : 277;
					}
					request.reply({ body: generateResultDTO(result) });
				}).as('rootMedia');
			});
			cy.visit(route('/'));
			cy.wait('@rootMedia');
			cy.getCy('media-overview-filter-btn').filter(':visible').click();
			cy.getCy('media-filter-menu-category-quality').should('be.visible');
			cy.getCy('media-filter-menu-category-comparisonState').should(type === PlexMediaType.OtherVideos ? 'not.exist' : 'be.visible');
			cy.getCy('media-filter-menu-category-audioLanguage').should('be.visible');
			cy.getCy('media-filter-menu-category-subtitleLanguage').click();
			cy.getCy('media-filter-loading').should('be.visible').then(() => releaseMetadata(['nld']));
			cy.getCy('media-filter-language-subtitleLanguage-nld').click();
			cy.wait('@rootMedia').its('request.query').should('include', {
				mediaType: type, subtitleLanguage: 'nld', filterOwnedMedia: 'true', filterOfflineMedia: 'true',
			}).and('not.have.property', 'plexLibraryId');
			cy.getCy('media-filter-chip-subtitleLanguage').filter(':visible').should('contain.text', 'Dutch');
			if (type === PlexMediaType.TvShow) {
				cy.getCy('media-overview-bar-header').should('contain.text', '11 Seasons').and('contain.text', '151 Episodes');
			}
		});
	}

	it('shows both language categories in a library before its filter metadata arrives', () => {
		const { promise: metadataReady, resolve: releaseMetadata } = Promise.withResolvers<string[]>();
		cy.basePageSetup({ plexServerCount: 1, plexMovieLibraryCount: 1, movieCount: 2, firstTimeSetup: false }).then(({ plexLibraries }) => {
			const library = plexLibraries.find((item) => item.type === PlexMediaType.Movie)!;
			cy.intercept('GET', PlexLibraryPaths.getMetadataFilter(library.id, { excludeRoles: true, mediaType: library.type }), async (request) => {
				const audioLanguages = await metadataReady;
				request.reply({ body: generateResultDTO({ roles: [], genres: [], countries: [], qualities: [], audioLanguages, subtitleLanguages: [] }) });
			});
			cy.visit(route(`/movies/${library.id}`));
		});
		cy.getCy('media-overview-filter-btn').filter(':visible').click();
		cy.getCy('media-filter-menu-category-subtitleLanguage').should('be.visible');
		cy.getCy('media-filter-menu-category-audioLanguage').click();
		cy.getCy('media-filter-loading').should('be.visible').then(() => releaseMetadata(['eng']));
		cy.getCy('media-filter-language-audioLanguage-eng').should('contain.text', 'English');
		cy.getCy('media-filter-back').click();
		cy.getCy('media-filter-menu-category-subtitleLanguage').click();
		cy.get('.media-filter-menu-list [role="status"]').should('contain.text', 'No matching languages found.');
	});

	it('shows a failed request separately from empty results and retries only the failed filters', () => {
		setupVisibilityFixture();
		let unavailable = true;
		cy.intercept({ method: 'GET', pathname: '/api/PlexLibrary/0/metadata-filter' }, (request) => {
			if (unavailable) {
				request.alias = 'failedOptions';
				request.destroy();
			}
		});
		cy.visit(route('/'));
		cy.wait('@failedOptions');
		cy.wait('@scopeMedia-false-false');
		cy.wait('@scopeMetadata-false-false');
		cy.getCy('media-overview-filter-btn').filter(':visible').click();
		cy.getCy('media-filter-menu-category-audioLanguage').click();
		cy.get('.media-filter-menu-list [role="alert"]').should('contain.text', 'Could not load filter options.');
		cy.then(() => {
			unavailable = false;
		});
		cy.getCy('media-filter-retry').click();
		cy.wait('@scopeFilter-false-false');
		cy.getCy('media-filter-language-audioLanguage-eng').should('be.visible');
		cy.get('@scopeMedia-false-false.all').should('have.length', 1);
		cy.get('@scopeMetadata-false-false.all').should('have.length', 1);
	});

	it('keeps filter favorites and keyboard search usable at a narrow 320px mobile viewport', () => {
		const width = 320;
		cy.viewport(width, 667);
		setupVisibilityFixture();
		cy.visit(route('/'));
		cy.wait('@scopeMedia-false-false');
		cy.wait('@scopeFilter-false-false');
		cy.wait('@scopeMetadata-false-false').its('response.body.value.roles').should('deep.equal', []);
		cy.getCy('media-overview-filter-btn').filter(':visible').click();
		cy.getCy('media-filter-menu-category-roles').click();
		const favorite = 'media-filter-favorite-roles-11';
		cy.getCy(favorite).should('be.visible').should(($button) => {
			const bounds = $button[0]!.getBoundingClientRect();
			expect(bounds.right).to.be.at.most(width);
			expect(bounds.left).to.be.at.least(0);
		}).click();
		cy.getCy(favorite).should('have.attr', 'aria-pressed', 'true');
		cy.getCy('media-filter-search').should('have.attr', 'aria-label').and('include', 'Search:');
		cy.getCy('media-filter-search').click();
		cy.focused().should('match', '.media-filter-menu-list input[aria-label]').type('No such option');
		cy.get('.media-filter-menu-list [role="status"]').should('contain.text', 'No matching options found.');
		cy.focused().type('{esc}');
		cy.getCy(favorite).should('be.visible');
		cy.focused().should('have.value', '').type('{esc}');
		cy.get('.media-filter-menu-list input').should('not.exist');
		cy.getCy('media-filter-search').should('have.focus');
		cy.get('body').type('{esc}');
		cy.get('.media-filter-menu-list').should('not.exist');
	});

	it('pins favorites without applying filters and shares only language favorites across menus', () => {
		setupVisibilityFixture();
		cy.visit(route('/'));
		cy.wait('@scopeMedia-false-false');
		cy.wait('@scopeFilter-false-false');
		const categories = [
			[MediaMetaDataTypes.Genres, '33', 'Visible-library genre'],
			[MediaMetaDataTypes.Country, '33', 'Poland'],
			[MediaMetaDataTypes.Roles, '33', 'Zoe'],
			[MediaMetaDataTypes.AudioLanguage, 'eng', 'English'],
		] as const;
		cy.getCy('media-overview-filter-btn').filter(':visible').click();
		for (const [category, id, label] of categories) {
			cy.getCy(`media-filter-menu-category-${category}`).click();
			cy.getCy(`media-filter-favorite-${category}-${id}`).should('have.attr', 'aria-pressed', 'false');
			cy.getCy(`media-filter-favorite-${category}-${id}`).click();
			cy.get('.media-filter-menu-list [role="button"][aria-pressed]').first().should('have.text', label).and('have.attr', 'aria-pressed', 'false');
			cy.getCy('media-filter-back').click();
		}
		cy.get('@scopeMedia-false-false.all').should('have.length', 1);
		cy.getCy('media-filter-menu-category-audioLanguage').click();
		cy.getCy('media-filter-search').click();
		cy.get('.media-filter-menu-list input').type('nld');
		cy.getCy('media-filter-favorite-audioLanguage-eng').should('not.exist');
		cy.getCy('media-filter-language-audioLanguage-nld').click();
		cy.wait('@scopeMedia-false-false').its('request.query').should('include', { audioLanguage: 'nld' });
		cy.get('.media-filter-menu-list').should('not.exist');
		cy.getCy('media-overview-filter-btn').filter(':visible').click();
		cy.getCy('media-filter-menu-all').click();
		cy.wait('@scopeMedia-false-false').its('request.query').should('not.have.property', 'audioLanguage');
		cy.get('.media-filter-menu-list').should('not.exist');
		cy.location('search').should('not.include', 'audioLanguage');
		cy.reload();
		cy.wait('@scopeFilter-false-false');
		cy.getCy('media-overview-filter-btn').filter(':visible').click();
		for (const [category, id] of categories) {
			cy.getCy(`media-filter-menu-category-${category}`).click();
			cy.get('[data-cy^="media-filter-favorite-"]').first().should('have.attr', 'data-cy', `media-filter-favorite-${category}-${id}`);
			cy.getCy(`media-filter-favorite-${category}-${id}`).should('have.attr', 'aria-pressed', 'true');
			cy.getCy('media-filter-back').click();
		}
		cy.getCy('media-filter-menu-category-subtitleLanguage').click();
		cy.get('[data-cy^="media-filter-favorite-"]').first().should('have.attr', 'data-cy', 'media-filter-favorite-subtitleLanguage-eng');
		cy.getCy('media-filter-favorite-subtitleLanguage-eng').should('have.attr', 'aria-pressed', 'true');
		cy.getCy('media-filter-favorite-subtitleLanguage-eng').click();
		cy.get('[data-cy^="media-filter-favorite-"]').first().should('have.attr', 'data-cy', 'media-filter-favorite-subtitleLanguage-nld');
		cy.getCy('media-filter-favorite-subtitleLanguage-eng').should('have.attr', 'aria-pressed', 'false');
	});

	it('keeps a favorite on the same actor when a refreshed catalog reuses the old ID', () => {
		const roles = Array.from({ length: 1000 }, (_, i) => ({ id: i + 1, name: `Actor ${String(i).padStart(4, '0')}` }));
		setupVisibilityFixture(roles);
		cy.visit(route('/'));
		cy.wait('@scopeFilter-false-false');
		cy.wait('@scopeMedia-false-false');
		cy.getCy('media-overview-filter-btn').filter(':visible').click();
		cy.getCy('media-filter-menu-category-roles').click();
		cy.wait('@roles').its('request.query').should('include', { filterOwnedMedia: 'false', filterOfflineMedia: 'false' });
		cy.getCy('media-filter-roles-1').should('be.visible');
		cy.getCy('media-filter-roles-1000').should('not.exist');
		cy.getCy('media-filter-options').scrollTo('bottom');
		cy.getCy('media-filter-favorite-roles-1000').should('be.visible').click();
		cy.getCy('media-filter-options').scrollTo('top');
		cy.getCy('media-filter-roles-1000').should('be.visible').and('have.text', 'Actor 0999');
		cy.then(() => {
			roles[999]!.id = 1;
			roles[0]!.id = 1000;
		});
		cy.reload();
		cy.wait('@scopeFilter-false-false');
		cy.wait('@scopeMedia-false-false');
		cy.getCy('media-overview-filter-btn').filter(':visible').click();
		cy.getCy('media-filter-menu-category-roles').click();
		cy.getCy('media-filter-favorite-roles-1').should('have.attr', 'aria-pressed', 'true');
		cy.getCy('media-filter-favorite-roles-1000').should('have.attr', 'aria-pressed', 'false');
		cy.getCy('media-filter-roles-1').click();
		cy.wait('@scopeMedia-false-false').its('request.query').should('include', { roleId: '1' });
	});

	it('drops a movie genre before requesting music even when the genre ID exists in both catalogs', () => {
		setupVisibilityFixture();
		cy.visit(route('/?genreId=11'));
		cy.wait('@scopeMedia-false-false').its('request.query').should('include', { mediaType: PlexMediaType.Movie, genreId: '11' });
		cy.getCy('media-filter-chip-genreId').filter(':visible').should('contain.text', genres[0]!.name);
		cy.getCy('media-overview-bar-header').find('.media-overview-bar-header__item').click();
		cy.getCy(`media-overview-type-${PlexMediaType.MusicArtist}`).click();
		cy.wait('@scopeMedia-false-false').its('request.query').should('include', { mediaType: PlexMediaType.MusicArtist }).and('not.have.property', 'genreId');
		cy.location('search').should('not.include', 'genreId');
		cy.getCy('media-filter-chip-genreId').should('not.exist');
		cy.contains('Rock artist').should('be.visible');
		cy.wait('@scopeSettings-false-false').its('request.body.displaySettings.allOverviewViewMode').should('eq', PlexMediaType.MusicArtist);
		cy.reload();
		cy.wait('@scopeMedia-false-false').its('request.query').should('include', { mediaType: PlexMediaType.MusicArtist }).and('not.have.property', 'genreId');
		cy.contains('Rock artist').should('be.visible');
	});

	it('filters by audio and subtitle languages and removes the audio chip', () => {
		setupVisibilityFixture();
		cy.visit(route('/'));
		cy.wait('@scopeMedia-false-false');
		cy.wait('@scopeFilter-false-false');
		cy.contains('Owned-library genre movie').should('be.visible');
		cy.getCy('media-overview-filter-btn').filter(':visible').click();
		cy.getCy(`media-filter-menu-category-${MediaMetaDataTypes.AudioLanguage}`).click();
		cy.getCy('media-filter-language-audioLanguage-eng').should('contain.text', 'English').click();
		cy.wait('@scopeMedia-false-false').its('request.query').should('include', { audioLanguage: 'eng' });
		cy.location('search').should('include', 'audioLanguage=eng');
		cy.get('.media-filter-menu-list').should('not.exist');
		cy.contains('Offline-library genre movie').should('be.visible');
		cy.contains('Owned-library genre movie').should('not.exist');
		cy.getCy('media-overview-filter-btn').filter(':visible').click();
		cy.getCy(`media-filter-menu-category-${MediaMetaDataTypes.AudioLanguage}`).click();
		cy.getCy('media-filter-language-audioLanguage-eng').should('have.attr', 'aria-pressed', 'true');
		cy.getCy('media-filter-back').click();
		cy.getCy(`media-filter-menu-category-${MediaMetaDataTypes.SubtitleLanguage}`).click();
		cy.getCy('media-filter-language-subtitleLanguage-nld').should('contain.text', 'Dutch').click();
		cy.wait('@scopeMedia-false-false').its('request.query').should('include', { audioLanguage: 'eng', subtitleLanguage: 'nld' });
		cy.location('search').should('include', 'audioLanguage=eng').and('include', 'subtitleLanguage=nld');
		cy.get('.media-filter-menu-list').should('not.exist');
		cy.getCy('media-filter-chip-subtitleLanguage').filter(':visible').should('contain.text', 'Subtitle language: Dutch');
		cy.contains('Visible-library genre movie').should('be.visible');
		cy.contains('Offline-library genre movie').should('not.exist');
		cy.getCy('media-filter-chip-audioLanguage').filter(':visible').find('.q-chip__icon--remove').click();
		cy.wait('@scopeMedia-false-false').its('request.query').should('include', { subtitleLanguage: 'nld' }).and('not.have.property', 'audioLanguage');
		cy.location('search').should('not.include', 'audioLanguage').and('include', 'subtitleLanguage=nld');
		cy.contains('Owned-library genre movie').should('be.visible');
		cy.getCy('media-overview-filter-btn').filter(':visible').click();
		cy.getCy('media-filter-menu-all').click();
		cy.wait('@scopeMedia-false-false').its('request.query').should('not.have.property', 'subtitleLanguage');
		cy.contains('Offline-library genre movie').should('be.visible');
	});

	for (const [type, family] of [[PlexMediaType.Movie, 'movies'], [PlexMediaType.TvShow, 'tvshows']] as const) {
		it(`returns a directly opened ${family} detail to its library without a previous in-app entry`, () => {
			cy.basePageSetup({ plexAccountCount: 1, plexServerCount: 1, plexMovieLibraryCount: 1, plexTvShowLibraryCount: 1, movieCount: 1, tvShowCount: 1, firstTimeSetup: false }).then(({ plexLibraries, mediaData }) => {
				const library = plexLibraries.find((item) => item.type === type)!;
				const detail = mediaData.find((item) => item.libraryId === library.id)!.media[0]!;
				cy.intercept('GET', PlexMediaPaths.getMediaDetailByIdEndpoint(detail.id, { type }), { body: generateResultDTO(detail), ...headers });
				cy.visit(route(`/${family}/${library.id}/details/${detail.id}`));
				cy.get('.media-overview-bar button[aria-label="Back"]').click();
				cy.location('pathname').should('eq', `/${family}/${library.id}`);
			});
		});
	}

	it('opens a movie from its table title and returns to the same overview', () => {
		setupVisibilityFixture();
		cy.visit(route('/'));
		cy.wait('@scopeMedia-false-false');
		cy.getPageData().then(({ plexServers, plexLibraries, mediaData }) => {
			const library = plexLibraries.find((item) => item.plexServerId === plexServers[0]!.id)!;
			const movie = { ...mediaData.find((item) => item.libraryId === library.id)!.media[0]!, id: genres[0]!.id, title: `${genres[0]!.name} movie`, hasArt: false, hasThumb: false };
			cy.intercept('GET', PlexMediaPaths.getMediaDetailByIdEndpoint(movie.id, { type: PlexMediaType.Movie }), { body: generateResultDTO(movie), ...headers }).as('movieDetail');
			cy.contains('.media-table-row', movie.title).find('[role="checkbox"]').click();
			cy.location('pathname').should('eq', '/');
			cy.contains('.media-table-row--title', movie.title).click();
			cy.location('pathname').should('eq', `/movies/${library.id}/details/${movie.id}`);
			cy.wait('@movieDetail');
			cy.get('.media-overview-bar button[aria-label="Back"]').click();
			cy.location('pathname').should('eq', '/');
			cy.location('search').should('include', 'scrollIndex=1');
			cy.contains('.media-table-row--title', movie.title).should('be.visible');
		});
	});

	for (const count of [1, 2]) {
		it(`submits toolbar selections from ${count} home library scopes`, () => {
			setupVisibilityFixture();
			cy.intercept('POST', '**/api/Download/preview', { body: generateResultDTO({ previews: [{ key: '1', title: 'Selected movies', size: 100, type: PlexMediaType.Movie, children: [], qualities: [] }], totalSize: 100, expanded: {} }), ...headers }).as('preview');
			cy.intercept('POST', '**/api/Download/create', { body: generateResultDTO({ movies: count, tvShows: 0, seasons: 0, episodes: 0, musicArtists: 0, musicAlbums: 0, musicTracks: 0, photoFolders: 0, photoImages: 0, otherVideos: 0, total: count }), ...headers }).as('create');
			cy.visit(route('/'));
			cy.wait('@scopeMedia-false-false');
			cy.getPageData().then(({ plexServers, plexLibraries }) => {
				const expected = plexServers.slice(0, count).map((server, index) => ({
					plexServerId: server.id, plexLibraryId: plexLibraries.find((library) => library.plexServerId === server.id)!.id,
					mediaIds: [genres[index]!.id], type: PlexMediaType.Movie, qualities: [], selectionKind: null, keepCompletedInDownloadFolder: false,
				}));
				for (const genre of genres.slice(0, count))
					cy.contains('.media-table-row', `${genre.name} movie`).find('[role="checkbox"]').click();
				cy.getCy('media-overview-bar-download-button').filter(':visible').click();
				cy.wait('@preview').its('request.body.downloadMedias').should('deep.equal', expected);
				cy.getCy('download-confirmation-submit').find('button').first().click();
				cy.wait('@create').its('request.body.downloadMedias').should('deep.equal', expected);
			});
		});
	}

	it('Keeps genre choices aligned with media after hiding and restoring owned and offline libraries', () => {
		// Arrange
		setupVisibilityFixture();

		// Act / Assert: initial choices include all three mock library scopes.
		cy.visit(route('/'));
		cy.getCy('page-load-completed').should('exist');
		cy.wait('@readPersistedSettings');
		cy.wait('@scopeMetadata-false-false').its('request.query').should('include', { filterOwnedMedia: 'false', filterOfflineMedia: 'false' });
		cy.wait('@scopeFilter-false-false');
		cy.wait('@scopeMedia-false-false');
		cy.contains('Owned-library genre movie').should('be.visible');
		cy.getCy('media-overview-filter-btn').filter(':visible').click();
		cy.getCy(`media-filter-menu-category-${MediaMetaDataTypes.Genres}`).click();
		cy.get('.media-filter-menu-list').should('contain.text', genres[0]!.name)
			.and('contain.text', genres[1]!.name).and('contain.text', genres[2]!.name);
		cy.get('body').type('{esc}');

		// Each step is a real options-dialog edit followed by refreshed media and choices.
		for (const step of [
			{ toggles: ['owned'], owned: true, offline: false, ids: [22, 33] },
			{ toggles: ['offline'], owned: true, offline: true, ids: [33] },
			{ toggles: ['owned', 'offline'], owned: false, offline: false, ids: [11, 22, 33] },
		]) {
			cy.getCy('media-overview-options-btn').filter(':visible').click();
			for (const toggle of step.toggles) {
				const checked = toggle === 'owned' ? step.owned : step.offline;
				cy.getCy(`media-options-hide-${toggle}-toggle`).should('have.attr', 'aria-checked', String(!checked))
					.click().should('have.attr', 'aria-checked', String(checked));
			}
			cy.getCy('dialog-close-button').filter(':visible').click();
			cy.wait(`@scopeMedia-${step.owned}-${step.offline}`).its('request.query').should('include', {
				filterOwnedMedia: String(step.owned), filterOfflineMedia: String(step.offline),
			});
			cy.wait(`@scopeMetadata-${step.owned}-${step.offline}`).then(({ request, response }) => {
				expect(request.query).to.include({ filterOwnedMedia: String(step.owned), filterOfflineMedia: String(step.offline) });
				expect(response, 'Metadata HTTP response').not.to.equal(undefined);
				expect(response!.statusCode).to.equal(200);
				expect(response!.body.value.mediaCount).to.equal(step.ids.length);
			});
			cy.wait(`@scopeFilter-${step.owned}-${step.offline}`).its('response.body.value.genres').should('deep.equal', step.ids);
			for (const genre of genres) {
				cy.contains(`${genre.name} movie`).should(step.ids.includes(genre.id) ? 'be.visible' : 'not.exist');
			}
			cy.getCy('media-overview-filter-btn').filter(':visible').click();
			cy.getCy(`media-filter-menu-category-${MediaMetaDataTypes.Genres}`).click();
			for (const genre of genres) {
				cy.get('.media-filter-menu-list').should(step.ids.includes(genre.id) ? 'contain.text' : 'not.contain.text', genre.name);
			}
			cy.get('body').type('{esc}');
			// Prove each changed setting survives a fresh page load, not just restoration.
			cy.wait(`@scopeSettings-${step.owned}-${step.offline}`).its('request.body.generalSettings').should('include', {
				hideMediaFromOwnedServers: step.owned, hideMediaFromOfflineServers: step.offline,
			});
			cy.reload();
			cy.getCy('page-load-completed').should('exist');
			cy.wait('@readPersistedSettings').its('response.body.value.generalSettings').should('include', {
				hideMediaFromOwnedServers: step.owned, hideMediaFromOfflineServers: step.offline,
			});
			cy.wait(`@scopeMetadata-${step.owned}-${step.offline}`).its('request.query').should('include', {
				filterOwnedMedia: String(step.owned), filterOfflineMedia: String(step.offline),
			});
			cy.wait(`@scopeFilter-${step.owned}-${step.offline}`).its('response.body.value.genres').should('deep.equal', step.ids);
			cy.wait(`@scopeMedia-${step.owned}-${step.offline}`);
		}
	});
});
