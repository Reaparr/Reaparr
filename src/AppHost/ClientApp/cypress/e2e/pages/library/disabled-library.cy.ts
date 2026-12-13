import { headers, route } from '@fixtures';
import { PlexLibraryPaths, SettingsPaths } from '@api-urls';
import { generateResultDTO } from '@mock';

describe('Disabled library overview', () => {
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
