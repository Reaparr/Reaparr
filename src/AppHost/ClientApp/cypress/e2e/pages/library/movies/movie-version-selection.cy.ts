import { route, headers } from '@fixtures';
import { generatePlexMedia, generateResultDTO } from '@mock';
import { AudioQuality, PlexMediaType, VideoQuality } from '@dto';
import { PlexMediaPaths } from '@api-urls';

describe('Movie version selection', () => {
	it('replaces a previous version with a multipart version for preview and creation', () => {
		cy.basePageSetup({ plexAccountCount: 1, plexServerCount: 1, plexMovieLibraryCount: 1, movieCount: 1, firstTimeSetup: false }).then(({ config, plexLibraries }) => {
			const library = plexLibraries.find((item) => item.type === PlexMediaType.Movie)!;
			const mediaData = ['single.mkv', 'part1.mkv', 'part2.mkv'].map((fileName, index) => ({ fileName, id: 501 + index, plexApiPartId: 901 + index, plexApiMediaId: index === 0 ? 3 : 4, size: 1000, duration: 60000, videoCodec: 'h264', videoQuality: VideoQuality.FullHD, audioQuality: AudioQuality.None, audioCodec: 'aac' }));
			const movie = generatePlexMedia({ config, partialData: { id: 801, type: PlexMediaType.Movie, plexLibraryId: library.id, plexServerId: library.plexServerId, mediaData, hasArt: false, hasThumb: false } });
			cy.intercept('GET', PlexMediaPaths.getMediaDetailByIdEndpoint(movie.id, { type: PlexMediaType.Movie }), { body: generateResultDTO(movie), ...headers });
			cy.intercept('POST', '**/api/Download/preview', { body: generateResultDTO({ previews: [{ key: '801', title: movie.title, size: 2000, type: PlexMediaType.Movie, qualities: [], children: [] }], totalSize: 2000, expanded: {} }), ...headers }).as('preview');
			cy.intercept('POST', '**/api/Download/create', { body: generateResultDTO({ movies: 1, total: 1 }), ...headers }).as('create');
			cy.visit(route(`/movies/${library.id}/details/${movie.id}`));
			const checkbox = (name: string) => cy.contains('tr', name).find('[role="checkbox"]');
			checkbox('single.mkv').click();
			checkbox('part1.mkv + part2.mkv').click();
			checkbox('single.mkv').should('have.attr', 'aria-checked', 'false');
			checkbox('part1.mkv + part2.mkv').should('have.attr', 'aria-checked', 'true');
			cy.getCy('media-overview-bar-download-button').filter(':visible').click();
			const expected = [{ mediaIds: [movie.id], type: PlexMediaType.Movie, plexServerId: library.plexServerId, plexLibraryId: library.id, qualities: [{ dataId: 502, mediaId: movie.id, mediaDataType: PlexMediaType.Movie, videoQuality: VideoQuality.FullHD, audioQuality: AudioQuality.None }], selectionKind: null, keepCompletedInDownloadFolder: false }];
			cy.wait('@preview').its('request.body.downloadMedias').should('deep.equal', expected);
			cy.getCy('download-confirmation-submit').find('button').first().click();
			cy.wait('@create').its('request.body.downloadMedias').should('deep.equal', expected);
		});
	});
});
