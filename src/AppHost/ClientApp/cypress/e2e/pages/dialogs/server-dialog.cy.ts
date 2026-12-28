import { PlexAccountPaths, PlexLibraryPaths, PlexServerConnectionPaths, PlexServerPaths, SettingsPaths } from '@api-urls';
import { BackgroundJobsPaths } from '@api/generated/BackgroundJobs';
import { headers } from '@fixtures';
import { JobStatus, JobTypes, MessageTypes, PlexAccessState, PlexSubscriptionStatus } from '@dto';
import { generateFailedResultDTO, generateJobStatusUpdate, generateResultDTO } from '@mock';

function openServerDialog(id: number) {
	cy.getCy(`server-drawer-item-${id}`).filter(':visible').first()
		.closest('.q-expansion-item').find('[data-cy^="server-dialog-"]').click();
}

describe('Reaparr Server Dialog', () => {
	beforeEach(() => {
		cy.hubClear();
		// The mock package's commands otherwise retain the previous document's window.
		Cypress.Commands.overwrite('hubPublish', (_original, hubName, messageType, payload) =>
			cy.window().then((autWindow) => {
				const hub = autWindow['cypress-signalr-mock']?.mocks.findLast((mock) => mock.name === hubName);
				if (!hub) {
					throw new Error(`SignalR mock hub ${hubName} is not ready in the current page`);
				}
				hub.publish(messageType, payload);
			}),
		);
		cy.basePageSetup({
			plexAccountCount: 1,
			plexServerCount: 5,
			plexMovieLibraryCount: 5,
		}).then(({ plexServers }) => {
			for (const server of plexServers) {
				cy.intercept('GET', PlexServerPaths.getPlexServerLocationEndpoint(server.id), {
					body: generateResultDTO({ countryCode: 'NL', city: 'Amsterdam', timeZone: 'Europe/Amsterdam' }), ...headers,
				}).as(`location-${server.id}`);
				for (const cachedOnly of [true, false]) {
					cy.intercept('GET', PlexServerPaths.getPlexServerCapabilitiesEndpoint(server.id, { cachedOnly }), {
						body: generateResultDTO({
							video: true, audio: false, allowSync: false, ownerHasPlexPass: true, activeVideoTranscodes: cachedOnly ? null : 0,
							resolutions: '1080p,720p', updatedAt: '2026-12-24T10:00:00Z',
						}), ...headers,
					}).as(`${cachedOnly ? 'capabilities' : 'live'}-${server.id}`);
				}
			}
		});
		cy.visitEmptyPage();
		cy.getCy('page-load-completed', { timeout: 20000 }).should('be.visible');
	});

	it('uses cached capabilities offline and retains the registered owner’s Plex Pass without a snapshot', () => {
		cy.getPageData().then(({ plexServers, plexServerConnections, plexAccounts, settings }) => {
			const server = plexServers.find((item) => item.isEnabled)!;
			settings.debugSettings.maskAccountNames = true;
			settings.debugSettings.aliasAccountNames = true;
			cy.intercept('GET', SettingsPaths.getUserSettingsEndpoint(), { body: generateResultDTO(settings), ...headers });
			cy.intercept('GET', PlexServerPaths.getAllPlexServersEndpoint(), {
				body: generateResultDTO(plexServers.map((item) => item.id === server.id ? { ...item, ownerId: 504 } : item)), ...headers,
			});
			const owner = { ...plexAccounts[0]!, plexId: 504, plexServerAccess: [server.id], subscriptionStatus: PlexSubscriptionStatus.Unknown };
			cy.intercept('GET', PlexAccountPaths.getAllPlexAccountsEndpoint(), { body: generateResultDTO([owner]), ...headers });
			cy.intercept('GET', PlexServerConnectionPaths.getAllPlexServerConnectionsEndpoint(), {
				body: generateResultDTO(plexServerConnections.map((connection) => ({
					...connection, latestConnectionStatus: { ...connection.latestConnectionStatus, isSuccessful: false },
				}))), ...headers,
			});
			cy.reload();
			cy.getPageData();
			openServerDialog(server.id);
			cy.wait(`@capabilities-${server.id}`);
			cy.getCy('server-data-capabilities').find('[aria-expanded="false"]').first().click();
			cy.getCy('server-information').contains('th', 'Owner').next().should('contain.text', 'Plex Pass');
			cy.getCy('server-plex-sync').should('have.text', 'No');
			cy.contains('th', 'Reaparr download connection').next().should('have.text', '—');
			cy.getCy('server-capabilities-updated').should('contain.text', '2026');
			cy.getCy('server-plex-sync').invoke('css', 'font-size').as('entrySize', { type: 'static' });
			cy.getCy('server-dialog-close-btn').click();
			cy.getCy('server-dialog-cy').should('not.exist');
			cy.intercept('GET', PlexServerPaths.getPlexServerCapabilitiesEndpoint(server.id, { cachedOnly: true }), {
				statusCode: 404, body: generateFailedResultDTO({ statusCode: 404 }), ...headers,
			});
			cy.intercept('GET', PlexAccountPaths.getAllPlexAccountsEndpoint(), {
				body: generateResultDTO([{ ...owner, subscriptionStatus: PlexSubscriptionStatus.PlexPass }]), ...headers,
			});
			cy.reload();
			cy.getPageData();
			openServerDialog(server.id);
			cy.getCy('server-data-capabilities').find('[aria-expanded="false"]').first().click();
			cy.get<string>('@entrySize').then((size) => {
				cy.getCy('server-data-capabilities').find('.q-alert--warning').contains('This server is offline. Reaparr has no saved capabilities or permissions to show.')
					.scrollIntoView().should('be.visible').and('have.css', 'font-size', size);
			});
			cy.getCy('server-information').contains('th', 'Owner').next().should('contain.text', 'Plex Pass');
			cy.getCy('server-information').contains('th', 'Personal pass required').next().should('have.text', 'No');
			cy.getCy('server-data-accounts').find('[aria-expanded="false"]').first().click();
			cy.getCy('server-data-accounts').find('th > span').invoke('text').then((alias) => {
				expect(alias).not.to.be.oneOf(['', '**MASKED**', owner.displayName]);
				cy.getCy('server-information').contains('th', 'Owner').next().should('contain.text', alias);
			});
			cy.getCy('remote-coverage').should('have.text', 'Remote video playback is covered by the server');
			cy.get(`@live-${server.id}.all`).should('have.length', 0);
		});
	});

	it('Should navigate the server dialog tabs when the navigation tabs are used and then close again', () => {
		cy.getPageData().then(({ plexServers }) => {
			const server = plexServers.find((item) => item.isEnabled)!;
			openServerDialog(server.id);
			cy.wait(`@location-${server.id}`).its('response.statusCode').should('equal', 200);
			cy.wait(`@capabilities-${server.id}`).its('response.statusCode').should('equal', 200);
			cy.contains('Netherlands').should('be.visible');
			cy.getCy('server-location').trigger('mouseenter');
			cy.get('.q-tooltip').should('contain.text', 'Amsterdam,').and('contain.text', 'Netherlands')
				.and('contain.text', 'Europe/Amsterdam (UTC+').should(($tooltip) => {
					// Quasar's pointer-transparent tooltip passes hit tests through to the table below it.
					const tooltip = $tooltip[0]!;
					const bounds = tooltip.getBoundingClientRect();
					expect($tooltip.css('opacity')).to.equal('1');
					expect($tooltip.css('visibility')).to.equal('visible');
					expect(bounds.height).to.be.greaterThan(0);
					expect(bounds.top).to.be.gte(0);
					expect(bounds.bottom).to.be.lte(tooltip.ownerDocument.documentElement.clientHeight);
				});
			cy.getCy('server-location').trigger('mouseleave');
			cy.getCy('server-information').find('td').contains(server.machineIdentifier).scrollIntoView().should('be.visible');
			cy.getCy('server-information').find('.q-text').should('have.css', 'text-align', 'right');
			cy.window().then((win) => {
				cy.stub(win.navigator.clipboard, 'writeText').as('copyIdentifier').resolves();
			});
			cy.getCy('server-information').contains('th', 'Machine Identifier').click();
			cy.get('@copyIdentifier').should('have.been.calledOnceWithExactly', server.machineIdentifier);
			cy.get('.q-notification').should('contain.text', 'Machine identifier copied to clipboard');
			cy.contains('Availability').click();
			cy.contains('Downloads paused by user').closest('table').should('not.contain.text', 'HTTP status')
				.find('.q-text').each(($date) => expect($date.css('text-align')).to.equal('right'));
			cy.getCy('server-data-network').find('[aria-expanded="false"]').first().click();
			cy.getCy('server-data-network').contains(server.publicAddress).scrollIntoView().should('be.visible');
			cy.getCy('server-data-network').contains('Amsterdam').should('be.visible');
			cy.getCy('server-data-capabilities').find('[aria-expanded="false"]').first().click();
			cy.getCy('server-data-network').find('[aria-expanded="false"]').should('exist');
			cy.getCy('server-plex-sync').scrollIntoView().should('be.visible').and('have.text', 'No');
			cy.getCy('server-data-capabilities').contains('1080p,720p').scrollIntoView().should('be.visible');
			cy.getCy('server-information').scrollIntoView().should('be.visible').and('contain.text', server.machineIdentifier);
			cy.contains('Netherlands').scrollIntoView().should('be.visible');
		});

		for (let i = 1; i <= 6; i++) {
			cy.getCy('server-dialog-tab-' + i).click();
			cy.getCy('server-dialog-tab-content-' + i)
				.should('exist')
				.and('be.visible');
		}

		cy.getCy('server-stats-export-image').should('be.visible');
		cy.getCy('server-dialog-tab-6').should('be.visible');
		cy.getCy('server-stats-export-image').should('be.visible');
		cy.getCy('server-dialog-tab-1').click();
		cy.getCy('server-stats-export-image').should('not.exist');
		cy.getCy('server-dialog-tab-6').click();
		cy.getCy('server-stats-export-image').should('be.visible');

		cy.getCy('server-dialog-close-btn').click();
		cy.getCy('server-dialog-cy').should('not.exist');

		cy.getCy('server-dialog-2').filter(':visible').first().click();
		cy.getCy('server-dialog-tab-6').click();
		cy.getCy('server-stats-export-image').should('be.visible');
		cy.getCy('server-dialog-close-btn').click();
		cy.getCy('server-dialog-cy').should('not.exist');
	});

	it('updates the selected route when a preferred connection changes without reopening the dialog', () => {
		cy.getPageData().then(({ plexServers, plexServerConnections }) => {
			const server = plexServers.find((item) => item.isEnabled)!;
			const base = plexServerConnections.find((item) => item.plexServerId === server.id)!;
			const direct = { ...base, chosenConnection: true, relay: false, local: false, latestConnectionStatus: { ...base.latestConnectionStatus, isSuccessful: true } };
			const local = { ...direct, id: 9001, chosenConnection: false, local: true, url: 'http://192.0.2.10:32401', port: 32401 };
			cy.intercept('GET', PlexServerConnectionPaths.getAllPlexServerConnectionsEndpoint(), {
				body: generateResultDTO([direct, local]), ...headers,
			});
			cy.intercept('GET', PlexServerPaths.setPreferredPlexServerConnectionEndpoint(server.id, local.id), { body: generateResultDTO(null), ...headers }).as('preferLocal');
			cy.intercept('GET', PlexServerPaths.getPlexServerByIdEndpoint(server.id), {
				body: generateResultDTO({ ...server, preferredConnectionId: local.id }), ...headers,
			}).as('updatedServer');
			cy.reload();
			cy.getPageData();
			openServerDialog(server.id);
			cy.contains('small', 'Selected connection').parent().should('contain.text', 'Direct');
			cy.getCy('server-dialog-tab-2').click();
			cy.contains('.server-connection-row', local.url).find('[role="radio"]').click();
			cy.wait(['@preferLocal', '@updatedServer']);
			cy.getCy('server-dialog-tab-1').click();
			cy.getCy('server-route').should('contain.text', 'Local').and('not.contain.text', 'Preferred:').trigger('mouseenter');
			cy.get('.q-tooltip').should('contain.text', `Preferred: ${local.url}`);
			cy.getCy('server-route').trigger('mouseleave');
			cy.getCy('server-data-network').find('[aria-expanded="false"]').first().click();
			cy.contains('th', 'Port').next().should('have.text', '32401');
		});
	});

	it('distinguishes direct access from Plex sync and toggles each timestamp independently', () => {
		cy.getPageData().then(({ plexServers, plexServerConnections }) => {
			const server = plexServers.find((item) => item.isEnabled)!;
			const direct = plexServerConnections.find((connection) => connection.plexServerId === server.id)!;
			cy.intercept('GET', PlexServerPaths.getAllPlexServersEndpoint(), {
				body: generateResultDTO(plexServers.map((item) => ({
					...item, createdAt: '2026-12-19T10:00:00Z', lastSeenAt: '2026-12-24T10:00:00Z',
				}))), ...headers,
			});
			cy.intercept('GET', PlexServerConnectionPaths.getAllPlexServerConnectionsEndpoint(), {
				body: generateResultDTO([{
					...direct, chosenConnection: true, relay: false, local: false,
					latestConnectionStatus: { ...direct.latestConnectionStatus, isSuccessful: true, lastChecked: '2026-12-29T08:00:00Z' },
				}]), ...headers,
			});
			cy.reload();
			cy.getPageData();
			cy.clock(Date.parse('2026-12-29T10:00:00Z'), ['Date']);
			openServerDialog(server.id);
			cy.getCy('server-data-network').find('[aria-expanded="false"]').first().click();
			cy.contains('th', 'Server local time').next().should('contain.text', '11:00:00');
			cy.getCy('server-information').find('button').closest('tr').find('th').click();
			cy.getCy('server-information').find('button').should('have.text', '10 days ago');
			cy.contains('Availability').click();
			cy.contains('th', 'Last seen by Plex').click().next().should('have.text', '5 days ago');
			cy.contains('th', 'Last checked').next().click('left').should('have.text', '2 hours ago');
			cy.getCy('server-information').find('button').should('have.text', '10 days ago').click().should('contain.text', '2026');
			cy.getCy('server-data-capabilities').find('[aria-expanded="false"]').first().click();
			cy.contains('th', 'Reaparr download connection').next().should('have.text', 'Direct');
			cy.contains('th', 'Sync allowed in Plex apps').next().should('have.text', 'No');
			cy.getCy('server-capabilities-updated').prev().click();
			cy.getCy('server-capabilities-updated').should('have.text', '5 days ago');
			cy.contains('Advanced network information').click();
			cy.contains('th', 'DNS rebinding protection').scrollIntoView().should('have.css', 'border-bottom-style', 'solid');
		});
	});

	it('shows the resolved server zone or UTC when location data is missing', () => {
		cy.clock(Date.parse('2026-12-24T10:00:00Z'), ['Date']);
		cy.getPageData().then(({ plexServers }) => {
			const server = plexServers.find((item) => item.isEnabled)!;
			for (const [countryCode, city, timeZone, expected] of [
				[null, null, null, 'UTC (UTC+00:00)'],
				['US', 'Portland', 'America/Los_Angeles', 'America/Los_Angeles (UTC-08:00)'],
				['IN', 'Mumbai', 'Asia/Kolkata', 'Asia/Kolkata (UTC+05:30)'],
			] as const) {
				cy.intercept('GET', PlexServerPaths.getPlexServerLocationEndpoint(server.id), {
					body: generateResultDTO({ countryCode, city, timeZone }), ...headers,
				});
				openServerDialog(server.id);
				cy.getCy('server-data-network').find('[aria-expanded="false"]').first().click();
				cy.getCy('server-data-network').contains('th', 'Time zone').scrollIntoView().should('be.visible');
				cy.getCy('server-data-network').contains('th', 'Time zone').next().should('have.text', expected);
				cy.getCy('server-dialog-close-btn').click();
				cy.getCy('server-dialog-cy').should('not.exist');
			}
		});
	});

	it('reports remote video coverage for a free viewer without registering the server owner', () => {
		cy.getPageData().then(({ plexServers, plexAccounts }) => {
			const server = plexServers.find((item) => item.isEnabled)!;
			cy.intercept('GET', PlexServerPaths.getAllPlexServersEndpoint(), {
				body: generateResultDTO(plexServers.map((item) => ({ ...item, ownerId: 504, owned: false }))), ...headers,
			});
			cy.intercept('GET', PlexAccountPaths.getAllPlexAccountsEndpoint(), {
				body: generateResultDTO([{ ...plexAccounts[0]!, plexId: 501, plexServerAccess: [server.id], subscriptionStatus: PlexSubscriptionStatus.None }]), ...headers,
			});
			cy.reload();
			cy.getPageData();
			for (const [ownerHasPlexPass, required, coverage] of [
				[true, 'No', 'is covered by the server'],
				[false, 'Yes', 'requires a pass'],
				[null, 'Unknown', 'coverage is unknown'],
			] as const) {
				cy.intercept({ method: 'GET', pathname: PlexServerPaths.getPlexServerCapabilitiesEndpoint(server.id) }, {
					body: generateResultDTO({ ownerHasPlexPass }), ...headers,
				});
				openServerDialog(server.id);
				cy.getCy('server-information').contains('th', 'Personal pass required').next().should('have.text', required);
				cy.getCy('server-information').contains('th', 'Owner').next().should(ownerHasPlexPass ? 'contain.text' : 'not.contain.text', 'Plex Pass');
				cy.getCy('server-data-accounts').find('[aria-expanded="false"]').first().click();
				cy.getCy('server-data-accounts').contains('th', 'No Pass').find('[data-cy="remote-coverage"]').scrollIntoView()
					.should('be.visible').and('have.text', `Remote video playback ${coverage}`);
				cy.getCy('server-dialog-close-btn').click();
				cy.getCy('server-dialog-cy').should('not.exist');
			}
		});
	});

	it('shows only registered accounts linked to this server and respects account masking', () => {
		cy.getPageData().then(({ plexAccounts, plexServers, settings }) => {
			const server = plexServers.find((item) => item.isEnabled)!;
			const account = plexAccounts[0]!;
			const accounts = [
				{ ...account, plexId: 501, displayName: 'Linked account', plexServerAccess: [server.id], subscriptionStatus: PlexSubscriptionStatus.RemoteWatchPass },
				{ ...account, id: account.id + 1, plexId: 502, displayName: 'Disabled account', isEnabled: false,
					plexServerAccess: [server.id], subscriptionStatus: PlexSubscriptionStatus.PlexPass },
				{ ...account, id: account.id + 2, plexId: 503, displayName: 'Other account', plexServerAccess: [], subscriptionStatus: PlexSubscriptionStatus.None },
			];
			cy.intercept('GET', PlexAccountPaths.getAllPlexAccountsEndpoint(), { body: generateResultDTO(accounts), ...headers });
			const grant = (id: number, plexLibraryId: number, day: number, state = PlexAccessState.Granted) => ({
				id, plexLibraryId, plexAccountId: account.id, plexServerId: server.id, state,
				createdAt: `2026-12-${day}T10:00:00Z`,
			});
			const events = [
				grant(5, 1, 26, PlexAccessState.Revoked), grant(4, 2, 25), grant(3, 1, 24),
				grant(2, 1, 20, PlexAccessState.Revoked), grant(1, 1, 15),
				{ ...grant(6, 3, 12), plexServerId: server.id + 1 },
				{ ...grant(7, 4, 19), plexAccountId: account.id + 1 },
			];
			cy.intercept('GET', PlexLibraryPaths.getPlexLibraryAccessTimelineEndpoint(), {
				body: generateResultDTO({ events, currentState: [] }), ...headers,
			});
			cy.intercept('GET', SettingsPaths.getUserSettingsEndpoint(), (req) => req.reply({ body: generateResultDTO(settings), ...headers }));
			for (const masked of [false, true]) {
				cy.then(() => {
					settings.debugSettings.maskAccountNames = masked;
				});
				cy.intercept('GET', PlexServerPaths.getAllPlexServersEndpoint(), {
					body: generateResultDTO(plexServers.map((item) => ({ ...item, ownerId: masked ? 504 : 501 }))), ...headers,
				});
				cy.intercept({ method: 'GET', pathname: PlexServerPaths.getPlexServerCapabilitiesEndpoint(server.id) }, {
					body: generateResultDTO(masked ? { video: true } : { allowSync: true, ownerHasPlexPass: true }), ...headers,
				});
				cy.reload();
				cy.getPageData();
				cy.clock(Date.parse('2026-12-29T10:00:00Z'), ['Date']);
				openServerDialog(server.id);
				cy.getCy('server-dialog-tab-content-1').should('not.contain.text', 'Ownership');
				cy.getCy('server-information').should('not.contain.text', 'Server Plex Pass');
				cy.getCy('server-data-accounts').find('[aria-expanded="false"]').first().click();
				cy.getCy('server-data-accounts').find('table').scrollIntoView();
				cy.getCy('server-data-accounts').find('th > span').should('have.length', 2).and('be.visible').then(($names) => {
					expect($names.toArray().map((name) => name.textContent)).to.have.members(masked ? ['**MASKED**', '**MASKED**'] : ['Linked account', 'Disabled account']);
				});
				cy.getCy('server-data-accounts').contains('th', 'Remote Watch Pass').should('contain.text', masked ? '**MASKED**' : 'Linked account');
				cy.getCy('server-data-accounts').contains('th', 'Plex Pass').should('contain.text', masked ? '**MASKED**' : 'Disabled account');
				cy.getCy('server-information').contains('th', 'Owner').next().should('not.contain.text', 'Plex Pass');
				cy.getCy('server-information').contains('th', 'Personal pass required').next().should('have.text', masked ? 'Unknown' : 'Yes');
				cy.getCy('remote-coverage').should('have.length', 2).each(($label) => {
					expect($label.text()).to.equal('Remote video playback is covered by this account');
				});
				cy.getCy('server-data-accounts').find('td button').should('have.length', 2).each(($date) => {
					cy.wrap($date).should('contain.text', '2026').closest('tr').find('th').click();
				});
				cy.getCy('server-data-accounts').contains('td', '5 days ago').click('left').should('contain.text', '2026');
				cy.getCy('server-data-accounts').contains('td', '10 days ago').should('be.visible');
				cy.clock().then((clock) => clock.restore());
				cy.getCy('server-data-capabilities').find('[aria-expanded="false"]').first().click();
				cy.getCy('server-plex-sync').scrollIntoView().should('be.visible').and('have.text', masked ? 'Unknown' : 'Yes');
			}
		});
	});

	it('Should keep many detailed library rows width-scaled and reachable while summary still fits', () => {
		// Arrange
		cy.getPageData().then((setup) => {
			const libraries = setup.plexServers.flatMap((server, serverIndex) => {
				const library = setup.plexLibraries.find((item) => item.plexServerId === server.id)!;
				return Array.from({ length: 30 }, (_, index) => ({
					...library,
					id: 10000 + serverIndex * 30 + index,
					title: `Statistics library ${String(index + 1).padStart(2, '0')}`,
				}));
			});
			cy.intercept('GET', PlexLibraryPaths.getAllPlexLibrariesEndpoint(), {
				statusCode: 200,
				body: generateResultDTO(libraries),
				...headers,
			});
		});
		cy.reload();
		cy.getCy('page-load-completed', { timeout: 20000 }).should('be.visible');
		cy.getCy('server-dialog-2').filter(':visible').first().click();
		cy.getCy('server-dialog-tab-6').click();

		for (const height of [800, 500]) {
			// Act
			cy.viewport(1280, height);
			cy.getCy('server-stats-detailed-tab').click();
			cy.getCy('server-stats-library-grid').find('[data-library-id]').should('have.length', 30);

			// Assert
			cy.getCy('server-stats-content').should(($content) => {
				const content = $content[0]!;
				const artwork = content.querySelector<HTMLElement>('[data-cy="server-stats-artwork"]')!;
				expect(artwork.getBoundingClientRect().width, 'detailed artwork scales by width only')
					.to.be.closeTo(Math.min(content.clientWidth, 1200), 2);
				expect(content.scrollHeight, 'many libraries require scrolling').to.be.greaterThan(content.clientHeight);
			});
			cy.getCy('server-stats-detailed-tab').then(($tab) => {
				const tabTop = $tab[0]!.getBoundingClientRect().top;
				cy.getCy('server-stats-content').scrollTo('bottom');
				cy.getCy('server-stats-content').should(($content) => {
					const content = $content[0]!;
					const lastRow = content.querySelector<HTMLElement>('[data-library-id]:last-child')!;
					const bounds = content.getBoundingClientRect();
					const rowBounds = lastRow.getBoundingClientRect();
					expect(rowBounds.top, 'last row starts inside scroll region').to.be.gte(bounds.top - 1);
					expect(rowBounds.bottom, 'last row ends inside scroll region').to.be.lte(bounds.bottom + 1);
				});
				cy.getCy('server-stats-detailed-tab').should(($fixedTab) => {
					expect($fixedTab[0]!.getBoundingClientRect().top, 'mode tabs remain fixed').to.equal(tabTop);
				});
			});
			cy.getCy('server-stats-summary-tab').click();
			cy.getCy('server-stats-content').should(($content) => {
				const content = $content[0]!;
				const artwork = content.querySelector<HTMLElement>('[data-cy="server-stats-artwork"]')!;
				const bounds = artwork.getBoundingClientRect();
				expect(bounds.width, 'summary fits width').to.be.lte(content.clientWidth + 1);
				expect(bounds.height, 'summary fits height').to.be.lte(content.clientHeight + 1);
			});
		}
	});

	it('masks library control labels without changing which library they address', () => {
		cy.getPageData().then(({ plexServers, plexLibraries, settings }) => {
			const server = plexServers.find((item) => item.isEnabled)!;
			const library = plexLibraries.find((item) => item.plexServerId === server.id)!;
			cy.intercept('GET', SettingsPaths.getUserSettingsEndpoint(), (req) => req.reply({ body: generateResultDTO(settings), ...headers }));
			for (const masked of [true, false]) {
				cy.then(() => {
					settings.debugSettings.maskLibraryNames = masked;
				});
				cy.reload();
				cy.getPageData();
				openServerDialog(server.id);
				cy.getCy('server-dialog-tab-4').click();
				cy.getCy(`library-toggle-${library.id}`).closest('.server-library-row').find('.help-row-label .q-text')
					.should('have.text', masked ? '**MASKED**' : library.title);
			}
		});
	});

	it('persists an edited server alias and keeps the masked name out of the editor', () => {
		cy.getPageData().then(({ plexServers, settings }) => {
			const server = plexServers.find((item) => item.isEnabled)!;
			const saved = settings.serverSettings.data.find((item) => item.machineIdentifier === server.machineIdentifier)!;
			cy.intercept('GET', SettingsPaths.getUserSettingsEndpoint(), (req) => req.reply({ body: generateResultDTO(settings), ...headers }));
			cy.intercept('PUT', PlexServerPaths.setServerAlias(server.id), (req) => {
				expect(req.body.serverAlias).to.equal('Family archive');
				saved.plexServerName = req.body.serverAlias;
				req.reply({ body: generateResultDTO(null), ...headers });
			}).as('aliasSave');
			openServerDialog(server.id);
			cy.getCy('server-dialog-cy').find('.editable-text-item').click();
			cy.get('.q-popup-edit input').should('have.value', server.name).clear().type('Family archive{enter}');
			cy.wait('@aliasSave');
			cy.getCy('server-dialog-cy').find('.editable-text-display').should('contain.text', 'Family archive');
			cy.reload();
			cy.getCy('page-load-completed', { timeout: 20000 }).should('be.visible');
			openServerDialog(server.id);
			cy.getCy('server-dialog-cy').find('.editable-text-display').should('contain.text', 'Family archive');
			cy.then(() => {
				settings.debugSettings.maskServerNames = true;
			});
			cy.reload();
			cy.getCy('page-load-completed', { timeout: 20000 }).should('be.visible');
			openServerDialog(server.id);
			cy.getCy('server-dialog-cy').find('.editable-text-item').should('contain.text', '**MASKED**').and('not.contain.text', 'Family archive');
			cy.getCy('server-dialog-tab-content-1').should('not.contain.text', server.machineIdentifier)
				.and('not.contain.text', server.publicAddress).and('not.contain.text', 'Amsterdam');
			cy.window().then((win) => {
				cy.stub(win.navigator.clipboard, 'writeText').as('maskedCopy').resolves();
			});
			cy.getCy('server-information').contains('th', 'Machine Identifier').click();
			cy.get('@maskedCopy').should('not.have.been.called');
			cy.getCy('server-data-network').find('[aria-expanded="false"]').first().click();
			cy.getCy('server-data-network').should('contain.text', '••••').and('not.contain.text', server.publicAddress);
			cy.get('.q-popup-edit input').should('not.exist');
			cy.get('@aliasSave.all').should('have.length', 1);
		});
	});

	it('Should keep server settings and confirmation open after disabling fails and recover on retry', () => {
		// Arrange: keep subsequent reads consistent with the successful retry.
		cy.getPageData().then((data) => {
			let servers = data.plexServers;
			const target = servers.find((server) => server.isEnabled);
			expect(target, 'enabled fixture server').not.to.equal(undefined);
			const serverId = target!.id;
			let attempts = 0;
			cy.intercept('GET', PlexServerPaths.getAllPlexServersEndpoint(), (request) => {
				request.reply({ statusCode: 200, body: generateResultDTO(servers), ...headers });
			});
			cy.intercept('PUT', PlexServerPaths.setServerEnabledEndpoint(serverId), (request) => {
				expect(request.body).to.deep.equal({ isEnabled: false });
				attempts++;
				if (attempts === 1) {
					request.reply({
						statusCode: 500,
						body: generateFailedResultDTO({
							statusCode: 500,
							errors: [{ message: 'Disabling failed', metadata: {}, reasons: [] }],
						}),
						...headers,
					});
					return;
				}
				servers = servers.map((server) => server.id === serverId ? { ...server, isEnabled: false } : server);
				request.reply({
					statusCode: 200, body: generateResultDTO(servers.find((server) => server.id === serverId)!), ...headers,
				});
			}).as('disableServer');

			openServerDialog(serverId);
			cy.getCy('server-dialog-tab-3').click();
			cy.getCy('server-enabled-toggle').should('have.attr', 'aria-checked', 'true').click();

			// Act
			cy.getCy('confirmation-dialog-confirmation-button').click();
			cy.wait('@disableServer').its('response.statusCode').should('equal', 500);
			cy.getCy('alert-dialog').should('be.visible').and('contain.text', 'Disabling failed');
			cy.getCy('close-alert-dialog').click();
			cy.getCy('alert-dialog').should('not.exist');

			// Assert: failure leaves both dialogs available and retry enabled.
			cy.getCy('confirmation-dialog').should('be.visible');
			// Settings stay mounted behind the foreground confirmation modal.
			cy.getCy('server-dialog-cy').should('exist');
			cy.getCy('server-enabled-toggle').should('have.attr', 'aria-checked', 'true');
			cy.getCy('confirmation-dialog-confirmation-button').should('not.be.disabled').click();
			cy.wait('@disableServer').its('response.statusCode').should('equal', 200);
			cy.getCy('confirmation-dialog').should('not.exist');
			cy.getCy('server-dialog-cy').should('not.exist');
			cy.reload();
			cy.getCy('page-load-completed', { timeout: 20000 }).should('be.visible');
			cy.getCy(`server-drawer-item-${serverId}`).should('not.exist');
		});
	});

	it('closes both dialogs on live acceptance before a lost DELETE response', () => {
		cy.getPageData().then(({ plexServers, plexAccounts }) => {
			const [target, other] = plexServers.filter((server) => server.isEnabled);
			if (!target || !other) throw new Error('Expected two enabled servers');
			const held = Promise.withResolvers<undefined>();
			let requested = false;
			cy.intercept('DELETE', PlexServerPaths.deletePlexServerEndpoint(target.id), async (request) => {
				requested = true;
				await held.promise;
				request.destroy();
			}).as('lostDelete');
			cy.intercept({ method: 'GET', pathname: PlexAccountPaths.getAllPlexAccountsEndpoint() }, {
				body: generateResultDTO(plexAccounts), ...headers,
			}).as('localAccounts');
			openServerDialog(target.id);
			cy.getCy('server-dialog-tab-5').click();
			cy.getCy('delete-server-button').click();
			cy.getCy('confirmation-dialog-confirmation-button').click();
			cy.wrap(null).should(() => expect(requested).to.equal(true));
			cy.getCy('confirmation-dialog').should('be.visible');
			cy.hubPublish('progress', MessageTypes.JobStatusUpdate, generateJobStatusUpdate({
				jobType: JobTypes.DeletePlexServerJob, jobStatus: JobStatus.Started,
				data: { plexServerId: target.id, serverName: target.name, deletedCount: 0, totalCount: 251 },
			}));
			cy.getCy('confirmation-dialog').should('not.exist');
			cy.getCy('server-dialog-cy').should('not.exist');
			cy.getCy(`server-drawer-item-${target.id}`).should('not.exist');
			cy.then(() => held.resolve(undefined));
			cy.getCy(`server-drawer-item-${other.id}`).should('exist');
			cy.getCy('alert-dialog').should('not.exist');
			cy.get('@lostDelete.all').should('have.length', 1);
			cy.get('@localAccounts.all').should('have.length', 0);
		});
	});

	it('keeps deletion retryable on failure and closes both dialogs as soon as the job is accepted', () => {
		cy.getPageData().then((data) => {
			let servers = data.plexServers;
			const id = servers.find((server) => server.isEnabled)!.id;
			cy.intercept('GET', PlexServerPaths.getAllPlexServersEndpoint(), (request) => {
				request.reply({ body: generateResultDTO(servers), ...headers });
			}).as('reloadServers');
			cy.intercept('GET', PlexLibraryPaths.getAllPlexLibrariesEndpoint(), {
				body: generateResultDTO(data.plexLibraries.filter((library) => library.plexServerId !== id)), ...headers,
			});
			let attempts = 0;
			cy.intercept('DELETE', PlexServerPaths.deletePlexServerEndpoint(id), (request) => {
				if (++attempts === 1) {
					request.reply({
						statusCode: 500,
						body: generateFailedResultDTO({
							statusCode: 500, errors: [{ message: 'Delete failed', metadata: {}, reasons: [] }],
						}),
						...headers,
					});
					return;
				}
				servers = servers.filter((server) => server.id !== id);
				request.reply({ statusCode: 200, body: generateResultDTO({}), ...headers });
			}).as('deleteServer');

			// The server list is requested only after authentication and SignalR setup.
			cy.reload();
			cy.getPageData();
			cy.wait('@reloadServers').its('response.statusCode').should('equal', 200);
			openServerDialog(id);
			cy.getCy('server-dialog-tab-5').click();
			cy.getCy('delete-server-button').click();
			cy.getCy('confirmation-dialog').should('contain.text', 'This cannot be undone.');
			cy.getCy('confirmation-dialog-confirmation-button').click();
			cy.wait('@deleteServer').its('response.statusCode').should('equal', 500);
			cy.getCy('alert-dialog').should('contain.text', 'Delete failed');
			cy.getCy('close-alert-dialog').click();
			cy.getCy('confirmation-dialog-confirmation-button').should('not.be.disabled').click();
			cy.wait('@deleteServer').its('response.statusCode').should('equal', 200);
			cy.getCy('confirmation-dialog').should('not.exist');
			cy.getCy('server-dialog-cy').should('not.exist');
			cy.getCy(`server-drawer-item-${id}`).should('not.exist');
			cy.get('@deleteServer.all').should('have.length', 2);
			cy.reload();
			cy.getPageData();
			cy.wait('@reloadServers').then(({ response }) => {
				const reloaded: typeof servers = response!.body.value;
				expect(reloaded.map((server) => server.id)).not.to.include(id);
			});
			const other = data.plexServers.find((server) => server.id !== id && server.isEnabled)!;
			cy.getCy(`server-drawer-item-${other.id}`).should('exist');
			cy.getCy(`server-drawer-item-${id}`).should('not.exist');
			const job = generateJobStatusUpdate({
				jobType: JobTypes.DeletePlexServerJob, jobStatus: JobStatus.Started,
				data: { plexServerId: id, deletedCount: 250, totalCount: 610 },
			});
			cy.intercept('GET', BackgroundJobsPaths.getAllBackgroundJobsEndpoint(), { body: generateResultDTO([job]), ...headers });
			cy.visitEmptyPage();
			cy.getPageData();
			cy.getCy('background-activity-button').click();
			cy.getCy(`${JobTypes.DeletePlexServerJob}activity-button-${id}`).should('contain.text', '250 / 610 (40%)');
			cy.hubPublish('progress', MessageTypes.JobStatusUpdate, { ...job, status: JobStatus.Failed });
			cy.getCy(`retry-server-deletion-${id}`).should('be.visible');
			cy.getCy(`server-drawer-item-${id}`).should('not.exist');
			cy.intercept('GET', BackgroundJobsPaths.getAllBackgroundJobsEndpoint(), { body: generateResultDTO([]), ...headers });
			cy.intercept('GET', PlexServerPaths.getPlexServerDeletionsEndpoint(), {
				body: generateResultDTO([{ plexServerId: id, serverName: 'Failed deletion' }]), ...headers,
			});
			cy.visitEmptyPage();
			cy.getPageData();
			cy.getCy('background-activity-button').click();
			cy.getCy(`server-deletion-failed-${id}`).find('button').should('have.length', 1).and('contain.text', 'Retry deletion').click();
			cy.wait('@deleteServer').its('response.statusCode').should('equal', 200);
			cy.getCy(`server-deletion-failed-${id}`).should('not.exist');
			cy.getCy(`server-drawer-item-${id}`).should('not.exist');
			cy.hubPublish('progress', MessageTypes.JobStatusUpdate, generateJobStatusUpdate({
				jobType: JobTypes.DeletePlexServerJob, jobStatus: JobStatus.Completed, data: { plexServerId: id },
			}));
			cy.getCy('background-activity-button-badge').should('not.exist');
			cy.get('.q-notification').should('contain.text', 'Deleted Plex server');
			cy.getCy(`server-drawer-item-${id}`).should('not.exist');
		});
	});

	const responsiveViewports = [
		{ width: 320, height: 568 },
		{ width: 568, height: 320 },
		{ width: 768, height: 1024 },
		{ width: 1280, height: 800 },
	] as const;

	for (const viewport of responsiveViewports) {
		it(`keeps every server settings tab usable at ${viewport.width}x${viewport.height}`, () => {
			cy.viewport(viewport.width, viewport.height);
			if (viewport.width <= 1023) {
				cy.getCy('navigation-drawer-toggle')
					.filter(':visible')
					.first()
					.should('have.attr', 'aria-expanded', 'false');
				cy.getCy('navigation-drawer-toggle').filter(':visible').first().click();
				cy.getCy('navigation-drawer-toggle')
					.filter(':visible')
					.first()
					.should('have.attr', 'aria-expanded', 'true');
				cy.get('.navigation-drawer').should('be.visible');
			}
			cy.getCy('server-dialog-2').filter(':visible').first().scrollIntoView().click();
			cy.get('.server-dialog-tabs [role="tab"]').should(($tabs) => {
				const first = $tabs[0]!.getBoundingClientRect();
				const second = $tabs[1]!.getBoundingClientRect();
				if (viewport.width <= 599) {
					expect(second.top, 'mobile tabs share a row').to.be.closeTo(first.top, 1);
					expect(second.left, 'mobile tabs run horizontally').to.be.gte(first.right - 1);
				} else {
					expect(second.left, 'desktop tabs share a column').to.be.closeTo(first.left, 1);
					expect(second.top, 'desktop tabs run vertically').to.be.gte(first.bottom - 1);
				}
			});
			cy.getCy('server-dialog-cy').should('be.visible').then(($dialog) => {
				const dialogRect = $dialog[0]!.getBoundingClientRect();
				expect(dialogRect.left, 'dialog starts inside viewport').to.be.gte(0);
				expect(dialogRect.right, 'dialog ends inside viewport').to.be.lte(viewport.width);
				cy.get('.server-dialog-tabs').then(($tabs) => {
					const tabsRect = $tabs[0]!.getBoundingClientRect();
					expect(tabsRect.left, 'tab bar starts inside dialog').to.be.gte(dialogRect.left);
					expect(tabsRect.right, 'tab bar ends inside dialog').to.be.lte(dialogRect.right);
					if (viewport.width <= 599)
						expect(tabsRect.height, 'mobile tab bar height').to.be.lte(48);
				});
			});

			cy.getCy('server-data-network').find('[aria-expanded="false"]').first().click();
			cy.getCy('server-data-network').find('table').should(($details) => {
				const details = $details[0]!;
				expect(details.parentElement!.clientHeight).to.be.gte(details.clientHeight);
			});
			cy.getCy('server-data-network').contains('Amsterdam').then(($city) => {
				$city[0]!.scrollIntoView({ block: 'center' });
			});
			cy.getCy('server-data-network').contains('Amsterdam').should('be.visible');
			for (let i = 1; i <= 6; i++) {
				cy.getCy('server-dialog-tab-' + i)
					.should('have.attr', 'aria-label');
				cy.getCy('server-dialog-tab-' + i).click();
				cy.getCy('server-dialog-tab-' + i)
					.should('have.attr', 'aria-selected', 'true');
				cy.getCy('server-dialog-tab-content-' + i).should('exist');
				cy.get('.tab-content').then(($content) => {
					const content = $content[0]!;
					const contentRect = content.getBoundingClientRect();
					expect(contentRect.height, `tab ${i} content height`).to.be.greaterThan(0);
					expect(contentRect.left, `tab ${i} content left`).to.be.gte(0);
					expect(contentRect.right, `tab ${i} content right`).to.be.lte(viewport.width);
					expect(content.scrollWidth, `tab ${i} horizontal overflow`).to.be.lte(content.clientWidth + 1);
				});
			}

			if (viewport.width <= 599) {
				cy.getCy('server-dialog-tab-2').click();
				cy.get('.server-connection-row__radio').first().should(($radio) => {
					const rect = $radio[0]!.getBoundingClientRect();
					expect(rect.width, 'preferred connection touch width').to.be.gte(44);
					expect(rect.height, 'preferred connection touch height').to.be.gte(44);
				});
			}

			if (viewport.width <= 1023) {
				cy.getCy('server-dialog-tab-5').click();
				cy.get('.server-command-button').first().scrollIntoView();
				cy.get('.server-command-button:visible').each(($button) => {
					expect($button[0]!.getBoundingClientRect().height, 'command touch height').to.be.gte(43.9);
				});
			}

			cy.getCy('server-dialog-close-btn').should('be.visible').click();
			cy.getCy('server-dialog-cy').should('not.exist');
		});
	}
});
