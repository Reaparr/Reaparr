import { PlexAccountPaths } from '@api-urls';
import { generateFailedResultDTO, generateRefreshPlexAccountAccessRapportDTO, generateResultDTO } from '@mock';

import { DialogType } from '@enums';
import { PlexAccessState } from '@dto';

function clickBackdrop() {
	cy.document().then((doc) => {
		const backdrop = doc.elementFromPoint(5, 5);
		expect(backdrop).to.have.class('q-dialog__backdrop');
		backdrop?.dispatchEvent(new MouseEvent('click', { bubbles: true, clientX: 5, clientY: 5 }));
	});
}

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

	it('opens immediately on both refreshes of the same account and replaces the first report', () => {
		cy.getPageData().then(({ plexAccounts, plexServers }) => {
			const accountId = plexAccounts[0]!.id;
			const serverId = plexServers[0]!.id;
			cy.getCy('account-selector-btn').click();

			for (const name of ['First server name', 'Second server name']) {
				const { promise: pending, resolve: release } = Promise.withResolvers<undefined>();
				cy.intercept('GET', PlexAccountPaths.refreshPlexAccountAccessEndpoint(accountId), (req) => pending.then(() => {
					req.reply({ body: generateResultDTO([{
						plexAccountId: accountId, plexAccountName: 'Refresh account', access: [{
							plexServerId: serverId, plexServerName: name, state: PlexAccessState.Updated,
							isServerOffline: false, libraryRefreshFailed: false, libraryAccess: [],
						}],
					}]) });
				})).as('refreshAccount');

				cy.getCy(`refresh-account-${accountId}-btn`).should('be.enabled').click();
				cy.getCy(DialogType.RefreshAccountAccessDialog).should('have.length', 1).and('be.visible');
				cy.getCy('refresh-account-access-loading').should('be.visible').and('contain.text', 'Refreshing Plex account access');
				cy.getCy(`refresh-account-access-tab-${accountId}`).should('not.exist');
				cy.getCy(`access-dialog-title-server-${serverId}`).should('not.exist');
				cy.getCy('refresh-account-access-dialog-hide-btn').click();
				cy.getCy(DialogType.RefreshAccountAccessDialog).should('not.exist').then(() => release(undefined));
				cy.wait('@refreshAccount').its('response.statusCode').should('eq', 200);
				cy.getCy(`access-dialog-title-server-${serverId}`).should('be.visible').and('have.text', name);
				clickBackdrop();
				cy.getCy(`access-dialog-title-server-${serverId}`).should('be.visible');
				cy.getCy('refresh-account-access-dialog-hide-btn').click();
				cy.getCy(DialogType.RefreshAccountAccessDialog).should('not.exist');
			}
		});
	});

	it('retries All accounts in place and distinguishes an empty success from a failure', () => {
		const url = PlexAccountPaths.refreshPlexAccountAccessEndpoint(0);
		const { promise: pending, resolve: release } = Promise.withResolvers<undefined>();
		cy.intercept('GET', url, { body: generateResultDTO([]) }).as('retryAll');
		cy.intercept({ method: 'GET', url, times: 1 }, (req) => pending.then(() => {
			req.reply({ statusCode: 502, body: generateFailedResultDTO({
				statusCode: 502,
				errors: [{ message: 'Plex could not return server access.', metadata: {}, reasons: [] }],
			}) });
		})).as('refreshAll');
		cy.getCy('account-selector-btn').click();
		cy.getCy('refresh-account-0-btn').click();
		cy.getCy('refresh-account-access-loading').should('be.visible');
		clickBackdrop();
		cy.getCy('refresh-account-access-dialog-hide-btn').click();
		cy.getCy(DialogType.RefreshAccountAccessDialog).should('not.exist').then(() => release(undefined));
		cy.wait('@refreshAll').its('response.statusCode').should('eq', 502);
		cy.getCy(DialogType.RefreshAccountAccessDialog).should('be.visible');
		cy.getCy('refresh-account-access-error').should('be.visible').and('contain.text', 'HTTP 502')
			.and('contain.text', 'Plex could not return server access.');
		cy.get('@retryAll.all').should('have.length', 0);
		cy.getCy('refresh-account-access-retry').focus().type('{enter}');
		cy.wait('@retryAll').its('response.statusCode').should('eq', 200);
		cy.getCy('refresh-account-access-empty').should('be.visible').and('contain.text', 'no access reports');
		cy.getCy('refresh-account-access-retry').should('not.exist');
		cy.getCy('refresh-account-access-error').should('not.exist');
		cy.getCy('refresh-account-access-dialog-hide-btn').click();
	});

	it('reopens All accounts with offline and healthy results without starting a second request', () => {
		cy.getPageData().then(({ plexAccounts, plexServers }) => {
			const { promise: pending, resolve: release } = Promise.withResolvers<undefined>();
			const reports = plexAccounts.map((account, index) => ({
				plexAccountId: account.id, plexAccountName: account.displayName,
				access: [{
					plexServerId: plexServers[index]!.id, plexServerName: plexServers[index]!.name,
					isServerOffline: index === 0, libraryRefreshFailed: false, state: PlexAccessState.Updated, libraryAccess: [],
				}],
			}));
			cy.intercept('GET', PlexAccountPaths.refreshPlexAccountAccessEndpoint(0), (req) => pending.then(() => {
				req.reply({ body: generateResultDTO(reports) });
			})).as('allAccounts');
			cy.getCy('account-selector-btn').click();
			cy.getCy('refresh-account-0-btn').click();
			cy.getCy('refresh-account-access-loading').should('be.visible');
			cy.getCy('refresh-account-access-dialog-hide-btn').click();
			cy.getCy(DialogType.RefreshAccountAccessDialog).should('not.exist').then(() => release(undefined));
			cy.wait('@allAccounts');
			cy.getCy(`access-dialog-server-offline-text-${plexServers[0]!.id}`).should('be.visible');
			cy.getCy(`refresh-account-access-tab-${plexAccounts[1]!.id}`).click();
			cy.getCy(`access-dialog-title-server-${plexServers[1]!.id}`).should('have.text', plexServers[1]!.name);
			cy.getCy('refresh-account-access-dialog-hide-btn').click();
			cy.getCy(DialogType.RefreshAccountAccessDialog).should('not.exist');
			cy.get('@allAccounts.all').should('have.length', 1);
		});
	});

	it('keeps successful account tabs alongside the failure reason when a batch partially fails', () => {
		cy.getPageData().then(({ plexAccounts, plexServers }) => {
			const account = plexAccounts[0]!;
			const server = plexServers[0]!;
			const reports = generateRefreshPlexAccountAccessRapportDTO({ plexAccounts: [account], plexServers: [server], plexLibraries: [] });
			cy.intercept('GET', PlexAccountPaths.refreshPlexAccountAccessEndpoint(0), {
				statusCode: 502,
				body: { ...generateFailedResultDTO({ statusCode: 502, errors: [{ message: 'Plex unavailable', metadata: {}, reasons: [] }] }), value: reports },
			});
			cy.getCy('account-selector-btn').click();
			cy.getCy('refresh-account-0-btn').click();
			cy.getCy('refresh-account-access-error').should('contain.text', 'Some Plex accounts').and('contain.text', 'Plex unavailable');
			cy.getCy(`access-dialog-title-server-${server.id}`).should('be.visible').and('have.text', server.name);
			cy.getCy('refresh-account-access-dialog-hide-btn').click();
		});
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
			Object.assign(healthyServer!, {
				isServerOffline: false,
				state: PlexAccessState.Updated,
				libraryAccess: plexLibraries
					.filter((library) => library.plexServerId === healthyServer!.plexServerId)
					.map((library) => ({
						plexLibraryName: library.title,
						plexLibraryId: library.id,
						plexServerId: library.plexServerId,
						state: PlexAccessState.Updated,
					})),
			});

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

describe('Server identity in access reports', () => {
	function verifyTooltip(id: number, timestamp: string) {
		// Quasar tooltips ignore pointer events, so a hit test sees the dialog underneath.
		cy.getCy(`access-server-tooltip-${id}`).should(($tooltip) => {
			const tooltip = $tooltip[0]!;
			expect(tooltip.checkVisibility({ checkOpacity: true, checkVisibilityCSS: true })).to.eq(true);
			const rect = tooltip.getBoundingClientRect();
			expect(rect.top).to.be.at.least(0);
			expect(rect.bottom).to.be.at.most(tooltip.ownerDocument.documentElement.clientHeight);
			expect(tooltip.innerText).to.contain(`Server ID: ${id}`).and.contain('Last seen by Plex:').and.contain(timestamp);
		});
	}

	it('distinguishes disabled and offline registrations with the same name and shows their own last-seen times', () => {
		cy.basePageSetup({
			plexAccountCount: 1,
			plexServerCount: 3,
			plexMovieLibraryCount: 0,
			plexTvShowLibraryCount: 0,
			override: {
				plexServer: (servers) => servers.map((server, index) => ({
					...server,
					name: 'DragonFlix',
					isEnabled: index !== 0,
					presence: index === 0,
					lastSeenAt: index === 0 ? '2026-12-14T22:16:28Z' : '2026-02-12T10:53:24Z',
				})),
			},
		});
		cy.visitEmptyPage();
		cy.getPageData().then(({ plexAccounts, plexServers }) => {
			const account = plexAccounts[0]!;
			const disabled = plexServers[0]!.id;
			const offline = plexServers[1]!.id;
			const revoked = plexServers[2]!.id;
			cy.intercept('GET', PlexAccountPaths.refreshPlexAccountAccessEndpoint(account.id), {
				body: generateResultDTO([{
					plexAccountId: account.id,
					plexAccountName: account.displayName,
					access: plexServers.map((server) => ({
						plexServerId: server.id, plexServerName: server.name, isServerOffline: server.id === offline,
						libraryRefreshFailed: false, libraryAccess: [],
						state: server.id === revoked ? PlexAccessState.Revoked : PlexAccessState.Updated,
					})),
				}]),
			}).as('refresh');
			cy.getCy('account-selector-btn').click();
			cy.getCy(`refresh-account-${account.id}-btn`).click();
			cy.wait('@refresh').its('response.statusCode').should('eq', 200);
			cy.getCy(`access-row-server-${disabled}`).within(() => {
				cy.getCy(`access-dialog-title-server-${disabled}`).should('have.text', 'DragonFlix');
				cy.getCy('status-indicator-disabled').should('be.visible');
				cy.getCy('status-indicator-online').should('not.exist');
			});
			cy.getCy(`access-dialog-server-disabled-text-${disabled}`).should('be.visible').and('contain.text', 'Disabled in Reaparr. Refresh skipped.');
			cy.getCy(`access-row-server-${offline}`).within(() => {
				cy.getCy(`access-dialog-title-server-${offline}`).should('have.text', 'DragonFlix');
				cy.getCy('status-indicator-offline').should('be.visible');
			});
			cy.getCy(`access-row-server-${revoked}`).within(() => cy.getCy('status-indicator-unchecked').should('be.visible'));
			cy.getCy(`access-server-status-${disabled}`).focus();
			verifyTooltip(disabled, '22:16:28 - 14/12/2026');
			cy.getCy(`access-server-status-${disabled}`).type('{esc}');
			cy.getCy(`access-server-tooltip-${disabled}`).should('not.exist');
			cy.getCy(`access-server-status-${offline}`).trigger('mouseenter');
			verifyTooltip(offline, '10:53:24 - 12/02/2026');
			cy.getCy(`access-server-status-${offline}`).trigger('mouseleave');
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
