import { DialogType } from '@enums';
import { PlexServerPaths } from '@api-urls';
import { generateRefreshPlexAccountAccessRapportDTO, generateResultDTO } from '@mock';

describe('Side bar', () => {
	it('Should display no library warning and allow the user to refresh the Plex account access when a server has no libraries', () => {
		cy.basePageSetup({
			plexAccountCount: 1,
			plexServerCount: 1,
			plexMovieLibraryCount: 0,
			plexTvShowLibraryCount: 0,
		});
		cy.visitEmptyPage();

		cy.getPageData().then(({ plexAccounts, plexServers, plexLibraries }) => {
			const data = generateRefreshPlexAccountAccessRapportDTO({
				plexAccounts, plexLibraries, plexServers,
			});

			const serverId = plexServers[0]!.id;
			const url = PlexServerPaths.refreshPlexServerAccountsAccessEndpoint(serverId);
			const { promise: pending, resolve: release } = Promise.withResolvers<undefined>();
			cy.intercept('POST', url, (req) => pending.then(() => {
				req.reply({ body: generateResultDTO(data) });
			})).as('refreshServer');

			cy.getCy(`server-drawer-item-${serverId}`).click();
			cy.getCy(`server-drawer-item-${serverId}-no-libraries`).click();
			cy.getCy('refresh-account-access-loading').should('be.visible');
			cy.getCy('refresh-account-access-dialog-hide-btn').click();
			cy.getCy(DialogType.RefreshAccountAccessDialog).should('not.exist');
			cy.getCy(`server-drawer-item-${serverId}-refresh-loading`).should('be.visible');
			cy.getCy('account-selector-btn').click();
			cy.getCy('refresh-account-0-btn').should('be.disabled');
			cy.getCy(`refresh-account-${plexAccounts[0]!.id}-btn`).should('be.disabled').then(() => release(undefined));
			cy.wait('@refreshServer').its('response.statusCode').should('eq', 200);
			cy.getCy(`access-dialog-title-server-${serverId}`).should('be.visible').and('have.text', plexServers[0]!.name);
			cy.get('@refreshServer.all').should('have.length', 1);
			cy.getCy('refresh-account-access-dialog-hide-btn').click();
			cy.getCy(DialogType.RefreshAccountAccessDialog).should('not.exist');
			cy.getCy('refresh-account-0-btn').should('be.enabled');
			cy.get('body').type('{esc}');
			cy.getCy(`server-drawer-item-${serverId}-no-libraries`).click();
			cy.wait('@refreshServer');
			cy.getCy(`access-dialog-title-server-${serverId}`).should('have.text', plexServers[0]!.name);
			cy.get('@refreshServer.all').should('have.length', 2);
			cy.getCy('refresh-account-access-dialog-hide-btn').click();
		});
	});

	it('Should warn when the library and server grants belong to different accounts', () => {
		cy.basePageSetup({
			seed: 201,
			plexAccountCount: 2,
			plexServerCount: 1,
			plexMovieLibraryCount: 1,
			plexTvShowLibraryCount: 0,
			override: {
				plexAccounts: (accounts) => accounts.map((account, index) => ({
					...account,
					isEnabled: true,
					plexServerAccess: index === 0 ? account.plexServerAccess : [],
					plexLibraryAccess: index === 1 ? account.plexLibraryAccess : [],
				})),
			},
		});
		cy.visitEmptyPage();
		cy.getPageData().then(({ plexServers, plexLibraries }) => {
			const server = plexServers[0]!;
			const library = plexLibraries[0]!;
			cy.getCy(`server-drawer-item-${server.id}`).find('.server-name-text').should('not.have.class', 'inaccessible-item-text').click();
			cy.getCy(`server-drawer-library-${library.id}`).should('have.class', 'inaccessible-item-text').click();
			cy.location('pathname').should('eq', `/movies/${library.id}`);
			cy.getCy('media-overview-inaccessible-library-banner').should('be.visible');
			cy.getCy('media-overview-bar-header').find('.inaccessible-library-title').should('be.visible').and('contain.text', library.title);
		});
	});

	it('Should strike through a server when all of its libraries are inaccessible', () => {
		cy.basePageSetup({
			plexAccountCount: 1,
			plexServerCount: 1,
			plexMovieLibraryCount: 1,
			plexTvShowLibraryCount: 0,
			override: {
				plexAccounts: (accounts) => accounts.map((account) => ({ ...account, plexServerAccess: [], plexLibraryAccess: [] })),
			},
		});
		cy.visitEmptyPage();

		cy.getPageData().then(({ plexServers }) => {
			const server = plexServers[0]!;

			cy.getCy(`server-drawer-item-${server.id}`)
				.find('.server-name-text')
				.should('have.class', 'inaccessible-item-text')
				.and('have.css', 'text-decoration-line', 'line-through');
		});
	});
});
