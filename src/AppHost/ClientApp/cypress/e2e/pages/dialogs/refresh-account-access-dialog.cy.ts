import { PlexAccountPaths } from '@api-urls';
import { generateRefreshPlexAccountAccessRapportDTO, generateResultDTO } from '@mock';

import { DialogType } from '@enums';
import { PlexAccessState } from '@dto';

describe('Refresh Account Access Dialog', () => {
	beforeEach(() => {
		cy.basePageSetup({
			plexAccountCount: 3,
			plexServerCount: 5,
			plexTvShowLibraryCount: 5,
			plexMovieLibraryCount: 5,
		});

		cy.visitEmptyPage();
	});

	it('Should navigate the plex account refresh dialog tabs when multiple account access are refreshed', () => {
		cy.getPageData().then(({ plexAccounts, plexServers, plexLibraries }) => {
			const data = generateRefreshPlexAccountAccessRapportDTO({
				plexAccounts, plexLibraries, plexServers,
			});

			cy.getCy('account-selector-btn').click();

			const plexAccountIds = plexAccounts.map((x) => x.id);
			for (const plexAccountId of [0, ...plexAccountIds]) {
				cy.intercept('GET', PlexAccountPaths.refreshPlexAccountAccessEndpoint(plexAccountId), {
					statusCode: 200,
					body: generateResultDTO(plexAccountId === 0 ? data : [data.find((x) => x.plexAccountId == plexAccountId)]),
				});

				cy.getCy(`refresh-account-${plexAccountId}-btn`).click();

				cy.getCy(DialogType.RefreshAccountAccessDialog).should('be.visible');

				function verifyTab(plexAccountId: number) {
					const rapport = data.find((x) => x.plexAccountId == plexAccountId)!;

					cy.getCy(`refresh-account-access-tree-${plexAccountId}`).within(() => {
						for (const server of rapport.access) {
							// Server row
							cy.getCy(`access-row-server-${server.plexServerId}`).within(() => {
								// Server Title
								cy.getCy(`access-dialog-title-server-${server.plexServerId}`)
									.should('contain', server.plexServerName);

								if (server.isServerOffline) {
									cy.getCy('status-indicator-offline').should('be.visible');
								}
							});

							// Server offline message
							if (server.isServerOffline) {
								cy.getCy(`access-dialog-server-offline-text-${server.plexServerId}`).should('exist');
							}

							for (const library of server.libraryAccess) {
								cy.getCy(`access-row-server-${server.plexServerId}-lib-${library.plexLibraryId}`).within(() => {
									// Server Title
									cy.getCy(`access-dialog-title-server-${server.plexServerId}-lib-${library.plexLibraryId}`)
										.should('contain', library.plexLibraryName);
								});
							}
						}
					});
				}

				if (plexAccountId === 0) {
					for (const id of plexAccountIds) {
						cy.getCy(`refresh-account-access-tab-${id}`).click();
						verifyTab(id);
					}
				} else {
					cy.getCy(`refresh-account-access-tab-${plexAccountId}`).click();
					verifyTab(plexAccountId);
				}

				cy.getCy('refresh-account-access-dialog-hide-btn').click();
			}
		});
	});
	it('Should distinguish a library-list failure from offline servers and keep other server results', () => {
		cy.getPageData().then(({ plexAccounts, plexServers, plexLibraries }) => {
			const [rapport] = generateRefreshPlexAccountAccessRapportDTO({ plexAccounts: [plexAccounts[0]!], plexLibraries, plexServers });
			const [failedServer, offlineServer, healthyServer] = rapport!.access;
			Object.assign(failedServer!, { isServerOffline: false, libraryRefreshFailed: true, libraryAccess: [] });
			Object.assign(offlineServer!, { isServerOffline: true, libraryAccess: [] });
			healthyServer!.isServerOffline = false;

			cy.intercept('GET', PlexAccountPaths.refreshPlexAccountAccessEndpoint(plexAccounts[0]!.id), {
				statusCode: 200,
				body: generateResultDTO([rapport]),
			});
			cy.getCy('account-selector-btn').click();
			cy.getCy(`refresh-account-${plexAccounts[0]!.id}-btn`).click();

			cy.getCy(`access-row-server-${failedServer!.plexServerId}`).within(() => {
				cy.getCy(`status-indicator-library-refresh-failed-${failedServer!.plexServerId}`).should('be.visible');
				cy.getCy('status-indicator-online').should('not.exist');
				cy.getCy('status-indicator-offline').should('not.exist');
			});
			cy.getCy(`access-dialog-library-refresh-failed-text-${failedServer!.plexServerId}`).should('be.visible');
			cy.getCy(`access-row-server-${offlineServer!.plexServerId}`).within(() => cy.getCy('status-indicator-offline').should('be.visible'));
			cy.getCy(`access-row-server-${healthyServer!.plexServerId}`).within(() => cy.getCy('status-indicator-online').should('be.visible'));
			cy.getCy('refresh-account-access-dialog-hide-btn').click();
		});
	});
});

describe('Access report screenshot masking', () => {
	for (const mask of ['account', 'server', 'library', 'none'] as const) {
		it(`Should respect the ${mask} mask independently`, () => {
			cy.basePageSetup({
				plexAccountCount: 1, plexServerCount: 1, plexMovieLibraryCount: 1,
				override: { settings: (settings) => ({ ...settings, debugSettings: {
					...settings.debugSettings,
					maskAccountNames: mask === 'account', maskServerNames: mask === 'server', maskLibraryNames: mask === 'library',
				} }) },
			});
			cy.visitEmptyPage();
			cy.getPageData().then(({ plexAccounts, plexLibraries }) => {
				const accountId = plexAccounts[0]!.id;
				const { id: libraryId, plexServerId } = plexLibraries[0]!;
				cy.intercept('GET', PlexAccountPaths.refreshPlexAccountAccessEndpoint(accountId), {
					body: generateResultDTO([{
						plexAccountId: accountId, plexAccountName: 'Report Account', access: [{
							plexServerId, plexServerName: 'Report Server', isServerOffline: false, libraryRefreshFailed: false, state: PlexAccessState.Updated,
							libraryAccess: [{ plexServerId, plexLibraryId: libraryId, plexLibraryName: 'Report Library', state: PlexAccessState.Revoked }],
						}],
					}]),
				});
				cy.getCy('account-selector-btn').click();
				cy.getCy(`refresh-account-${accountId}-btn`).click();
				cy.getCy(`refresh-account-access-tab-${accountId}`).should('have.text', mask === 'account' ? '**MASKED**' : 'Report Account');
				cy.getCy(`access-dialog-title-server-${plexServerId}`).should('have.text', mask === 'server' ? '**MASKED**' : 'Report Server');
				cy.getCy(`access-dialog-title-server-${plexServerId}-lib-${libraryId}`).should('have.text', mask === 'library' ? '**MASKED**' : 'Report Library');
			});
		});
	}
});
