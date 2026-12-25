import { headers, route } from '@fixtures';
import { generateFailedResultDTO, generateResultDTO } from '@mock';
import { FolderType, PlexMediaType, PhotoAssetKind, PhotoItemKind, type PhotoAlbumBrowseDTO, type PhotoAssetBrowseDTO } from '@dto';

const libraryId = 41;
const serverId = 3;
const albumId = 301;
const album: PhotoAlbumBrowseDTO = {
	id: albumId,
	plexServerId: serverId,
	plexLibraryId: libraryId,
	plexServerName: 'Photo server',
	plexLibraryTitle: 'Photo library',
	title: 'Downloadable album',
	hasThumbnail: false,
	plexApiRatingKey: 301,
	plexApiMetaDataKey: 301,
	assetCount: 1,
	assetBytes: 2048,
};

function setup(mixed = false, keepCompletedInDownloadFolder = false) {
	cy.intercept({ method: 'GET', pathname: '/api/**' }, (request) => {
		if (request.url.includes('/api/PlexPhoto/')) return;
		throw new Error(`Unmocked API request: ${request.method} ${request.url}`);
	});
	cy.basePageSetup({
		seed: 41,
		plexServerCount: 1,
		plexMovieLibraryCount: 1,
		plexTvShowLibraryCount: 0,
		movieCount: 0,
		tvShowCount: 0,
		firstTimeSetup: false,
		override: {
			plexServer: (items) => items.map((item) => ({ ...item, id: serverId, name: 'Photo server' })),
			plexServerConnections: (items) => items,
			plexLibraries: (items) => (mixed ? [libraryId, libraryId + 1] : [libraryId]).map((id) => ({ ...items[0]!, id, type: PlexMediaType.PhotoAlbum, plexServerId: serverId, defaultDestinationId: id === libraryId ? 42 : 5, title: `Photo library ${id}`, isEnabled: true, syncedAt: '2026-01-01T00:00:00Z' })),
			plexAccounts: (items) => items.map((item) => ({ ...item, plexServerAccess: [serverId], plexLibraryAccess: mixed ? [libraryId, libraryId + 1] : [libraryId] })),
			downloadTasks: (items) => items,
			settings: (settings) => ({
				...settings,
				confirmationSettings: { ...settings.confirmationSettings, askDownloadPhotoAlbumConfirmation: true, askDownloadPhotoImageConfirmation: false },
				downloadManagerSettings: { ...settings.downloadManagerSettings, keepCompletedInDownloadFolder },
			}),
			folderPaths: (items) => [...items, {
				id: 42, directory: '/OldPhotos', displayName: 'Removed photo destination',
				mediaType: PlexMediaType.PhotoAlbum, folderType: FolderType.PhotosFolder,
				isDefault: false, isValid: true,
			}],
		},
	});
	const albums = mixed ? [album, { ...album, id: albumId + 1, title: 'Second album', plexLibraryId: libraryId + 1 }] : [album];
	cy.intercept('GET', '**/api/PlexPhoto/albums*', {
		statusCode: 200,
		body: generateResultDTO({ items: albums, page: 1, pageSize: 100, totalCount: albums.length, totalAssetBytes: 2048 * albums.length }),
		...headers,
	}).as('photoAlbums');
	cy.intercept({ method: 'GET', pathname: '/api/PlexPhoto/assets' }, {
		statusCode: 200,
		body: generateResultDTO({ items: [], page: 1, pageSize: 100, totalCount: 0, totalBytes: 0 }),
		...headers,
	}).as('photoAssets');
	cy.intercept('POST', '**/api/Download/preview', (request) => {
		request.reply({
			statusCode: 200,
			body: generateResultDTO({
				previews: [{ key: 'album-301', title: album.title, type: PlexMediaType.PhotoAlbum, size: album.assetBytes, qualities: [], children: [] }],
				totalSize: album.assetBytes,
				expanded: { 'album-301': true },
			}),
			...headers,
		});
	}).as('photoPreview');
	cy.intercept('POST', '**/api/Download/create', (request) => {
		request.reply({
			statusCode: 200,
			body: generateResultDTO({ movies: 0, tvShows: 0, seasons: 0, episodes: 0, musicArtists: 0, musicAlbums: 0, musicTracks: 0, photoFolders: 1, photoImages: 1, otherVideos: 0, total: 2 }),
			...headers,
		});
	}).as('photoCreate');
}

describe('Photos download lifecycle', () => {
	let releasePreview: (() => void) | undefined;
	afterEach(() => {
		releasePreview?.();
		releasePreview = undefined;
	});

	it('sends an explicit album selector through preview and create without legacy quality selectors', () => {
		setup();
		cy.visit(route('/photos'));
		cy.wait('@photoAlbums');
		cy.getCy('change-view-mode-btn').filter(':visible').click();
		cy.getCy('view-mode-table-btn').filter(':visible').click();
		cy.getCy('photo-overview-table').contains('tbody tr', album.title).find('[role="checkbox"]').click();
		cy.getCy('media-overview-bar-download-button').click();
		cy.wait('@photoPreview').its('request.body').should((body) => {
			expect(body.downloadMedias).to.have.length(1);
			expect(body.downloadMedias[0]).to.include({ plexLibraryId: libraryId, plexServerId: serverId, type: PlexMediaType.PhotoAlbum, selectionKind: PhotoItemKind.Album });
			expect(body.downloadMedias[0].qualities).to.deep.equal([]);
			expect(body.destinationFolderPathId).to.equal(null);
		});
		cy.get('.download-confirmation-destination-path').should('contain.text', '/OldPhotos');
		cy.getCy('download-confirmation-submit').should('be.visible').click();
		cy.wait('@photoCreate').its('request.body.downloadMedias[0]').should('include', { type: PlexMediaType.PhotoAlbum, selectionKind: PhotoItemKind.Album });
		cy.get('@photoCreate').its('request.body.destinationFolderPathId').should('eq', null);
		cy.getCy('download-confirmation-submit').should('not.exist');
		cy.getCy('change-view-mode-btn').filter(':visible').click();
		cy.getCy('view-mode-poster-btn').filter(':visible').click();
		cy.getCy(`photo-album-${libraryId}-${albumId}`).should('be.visible');
	});

	it('requires confirmation for an album selected after an opted-out image and submits both only after approval', () => {
		setup(false, true);
		const image: PhotoAssetBrowseDTO = {
			id: 501, plexServerId: serverId, plexLibraryId: libraryId, plexServerName: album.plexServerName,
			plexLibraryTitle: album.plexLibraryTitle, title: 'Beach photo', assetKind: PhotoAssetKind.Image,
			hasThumbnail: false, plexApiRatingKey: 501, plexApiMetaDataKey: 501, originalFilename: 'beach.jpg', size: 1024, container: 'jpg',
		};
		cy.intercept({ method: 'GET', pathname: '/api/PlexPhoto/assets' }, {
			statusCode: 200, ...headers,
			body: generateResultDTO({ items: [image], page: 1, pageSize: 100, totalCount: 1, totalBytes: image.size }),
		});
		cy.visit(route('/photos?view=assets'));
		cy.getCy('change-view-mode-btn').filter(':visible').click();
		cy.getCy('view-mode-table-btn').filter(':visible').click();
		cy.getCy('photo-overview-table').contains('tbody tr', image.title).find('[role="checkbox"]').click();
		cy.getCy('change-view-mode-btn').filter(':visible').click();
		cy.getCy('view-mode-albums-btn').filter(':visible').click();
		cy.getCy('photo-overview-table').contains('tbody tr', album.title).find('[role="checkbox"]').click();
		cy.getCy('media-overview-bar-download-button').click();
		cy.wait('@photoPreview').its('request.body.downloadMedias').should((groups) => {
			expect(groups).to.have.length(2);
			expect(groups[0].mediaIds).to.deep.equal([image.id]);
			expect(groups[1].mediaIds).to.deep.equal([album.id]);
		});
		cy.get('.download-confirmation-destination').should('contain.text', 'Completed files stay in the download folder').and('contain.text', '/OldPhotos');
		cy.getCy('download-confirmation-cancel').click();
		cy.getCy('download-confirmation-submit').should('not.exist');
		cy.get('@photoCreate.all').should('have.length', 0);
		cy.getCy('media-overview-bar-download-button').click();
		cy.wait('@photoPreview');
		cy.getCy('download-confirmation-submit').find('button').last().click();
		cy.getCy('download-confirmation-destination-5').click();
		cy.wait('@photoPreview').then(({ request }) => {
			expect(request.body.destinationFolderPathId).to.equal(5);
			expect(request.body.downloadMedias.map((item: { keepCompletedInDownloadFolder: boolean }) => item.keepCompletedInDownloadFolder)).to.deep.equal([true, true]);
			cy.viewport(390, 844);
			cy.get('.download-confirmation-destination').should('be.visible').and('contain.text', 'Completed files stay in the download folder').and('contain.text', '/Photos')
				.should(($label) => expect($label[0]!.scrollWidth).to.be.at.most($label[0]!.clientWidth));
			cy.getCy('download-confirmation-submit').find('button').first().should('be.visible').click();
			cy.wait('@photoCreate').its('request.body').should('deep.equal', request.body);
		});
		cy.getCy('download-confirmation-submit').should('not.exist');
		cy.get('@photoCreate.all').should('have.length', 1);
	});

	it('inherits distinct library destinations in a single confirmed download', () => {
		setup(true);
		cy.visit(route('/photos'));
		cy.wait('@photoAlbums');
		cy.getCy('change-view-mode-btn').filter(':visible').click();
		cy.getCy('view-mode-table-btn').filter(':visible').click();
		for (const title of [album.title, 'Second album'])
			cy.getCy('photo-overview-table').contains('tbody tr', title).find('[role="checkbox"]').click();
		cy.getCy('media-overview-bar-download-button').click();
		cy.wait('@photoPreview').its('request.body.destinationFolderPathId').should('eq', null);
		cy.get('.download-confirmation-destination-path').should('contain.text', 'Use each library');
		cy.getCy('download-confirmation-submit').find('button').first().click();
		cy.wait('@photoCreate').its('request.body').should((body) => {
			expect(body.destinationFolderPathId).to.equal(null);
			expect(body.downloadMedias.map((selection: { plexLibraryId: number }) => selection.plexLibraryId)).to.have.members([libraryId, libraryId + 1]);
		});
	});

	it('recovers from a stale destination without closing the dialog or submitting a failed preview', () => {
		setup();
		let staleRejected = false;
		cy.intercept('POST', '**/api/Download/preview', (request) => {
			if (request.body.destinationFolderPathId === 42) {
				staleRejected = true;
				request.alias = 'missingDestination';
				request.reply({
					statusCode: 404,
					body: generateFailedResultDTO({
						statusCode: 404,
						errors: [{ message: 'Destination no longer exists', metadata: {}, reasons: [] }],
					}),
					...headers,
				});
			} else if (staleRejected) {
				request.alias = 'recoveredPreview';
				const { promise, resolve } = Promise.withResolvers<undefined>();
				releasePreview = () => {
					releasePreview = undefined;
					request.reply({
						statusCode: 200,
						body: generateResultDTO({
							previews: [{ key: 'album-301', title: 'Recovered album', type: PlexMediaType.PhotoAlbum, size: album.assetBytes, qualities: [], children: [] }],
							totalSize: album.assetBytes, expanded: {},
						}),
						...headers,
					});
					resolve(undefined);
				};
				return promise;
			}
		});
		cy.visit(route('/photos'));
		cy.wait('@photoAlbums');
		cy.getCy('change-view-mode-btn').filter(':visible').click();
		cy.getCy('view-mode-table-btn').filter(':visible').click();
		cy.getCy('photo-overview-table').contains('tbody tr', album.title).find('[role="checkbox"]').click();
		cy.getCy('media-overview-bar-download-button').click();
		cy.wait('@photoPreview').its('request.body.destinationFolderPathId').should('eq', null);
		cy.getCy('download-confirmation-submit').find('button').last().click();
		cy.getCy('download-confirmation-destination-42').click();
		cy.wait('@missingDestination').its('response.statusCode').should('eq', 404);
		cy.getCy('alert-dialog').should('not.exist');
		cy.getCy('download-confirmation-error').should('be.visible');
		cy.getCy('download-confirmation-submit').find('button').first().should('be.disabled');
		cy.get('@photoCreate.all').should('have.length', 0);
		cy.getCy('download-confirmation-submit').find('button').last().should('not.be.disabled').then(($arrow) => {
			if ($arrow.attr('aria-expanded') !== 'true') cy.wrap($arrow).click();
		});
		cy.getCy('download-confirmation-destination-5').click();
		cy.wrap(null).should(() => expect(releasePreview).to.be.a('function'));
		cy.getCy('download-confirmation-submit').find('button').first().should('be.disabled');
		cy.getCy('download-confirmation-submit').find('button').last().should('not.be.disabled').click();
		cy.get('@photoCreate.all').should('have.length', 0);
		cy.then(() => releasePreview!());
		cy.wait('@recoveredPreview').its('request.body').should('include', {
			destinationFolderPathId: 5, customDestinationFolderPath: '',
		});
		cy.getCy('download-confirmation-error').should('not.exist');
		cy.contains('Recovered album').should('be.visible');
		cy.get('.download-confirmation-destination-path').should('contain.text', '/Photos');
		cy.getCy('download-confirmation-submit').find('button').first().should('not.be.disabled').click();
		cy.wait('@photoCreate').its('request.body').should((body) => {
			expect(body.destinationFolderPathId).to.eq(5);
			expect(body.customDestinationFolderPath).to.eq('');
			expect(body.downloadMedias).to.have.length(1);
			expect(body.downloadMedias[0]).to.include({ type: PlexMediaType.PhotoAlbum, selectionKind: PhotoItemKind.Album });
			expect(body.downloadMedias[0].mediaIds).to.deep.equal([albumId]);
		});
		cy.get('@photoCreate.all').should('have.length', 1);
		cy.getCy('download-confirmation-submit').should('not.exist');
	});
});
