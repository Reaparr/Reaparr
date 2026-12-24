import { AuthenticationPaths, PlexAccountPaths, UpdatePaths } from '@api-urls';
import { headers, route } from '@fixtures';
import { generateFailedResultDTO, generateJobStatusUpdate, generateResultDTO, generateSupportedSorts } from '@mock';
import { JobStatus, JobTypes, MessageTypes, PlexAccessState, PlexMediaType } from '@dto';

describe('Same-tab dialog sessions', () => {
	it('opens one fresh access report, update and Help dialog after each sign-in without reloading', () => {
		cy.basePageSetup({
			seed: 199, plexAccountCount: 1, plexServerCount: 1, plexMovieLibraryCount: 1, plexTvShowLibraryCount: 0,
			movieCount: 1, movieDownloadTask: 0, tvShowDownloadTask: 0, maxServerConnections: 1,
		}).then(({ plexAccounts, plexServers, plexServerConnections }) => {
			const accountId = plexAccounts[0]!.id;
			const serverId = plexServers[0]!.id;
			let session = 0;
			let loggedIn = true;
			cy.intercept('GET', AuthenticationPaths.authenticationStatusEndpoint(), (req) => {
				req.reply({ statusCode: loggedIn ? 200 : 401, body: loggedIn
					? generateResultDTO({ isLoggedIn: true, userName: `session${session}`, claims: [] })
					: generateFailedResultDTO({ statusCode: 401 }) });
			});
			cy.intercept('POST', AuthenticationPaths.appUserLogOutEndpoint(), (req) => {
				loggedIn = false;
				req.reply({ body: generateResultDTO(null) });
			}).as('logout');
			cy.intercept('POST', AuthenticationPaths.appUserLoginEndpoint(), (req) => {
				loggedIn = true;
				session++;
				req.reply({ body: generateResultDTO(null) });
			}).as('login');
			cy.intercept('GET', '**/api/PlexLibrary/0/metadata*', {
				body: generateResultDTO({ countries: [], countryCount: 0, genres: [], genreCount: 0, roles: [], roleCount: 0, qualities: [], qualityCount: 0, mediaCount: 1, supportedSorts: generateSupportedSorts(PlexMediaType.Movie) }), ...headers,
			});
			cy.intercept('GET', UpdatePaths.checkForUpdateEndpoint(), (req) => {
				req.reply({ body: generateResultDTO({
					currentVersion: '1.0.0', newestVersion: `1.1.${session}`, isUpdateAvailable: true,
					releaseNotes: [{ version: `1.1.${session}`, releaseDate: '2026-02-01T00:00:00Z', notes: `Release for session ${session}`, isDevRelease: false }],
				}), ...headers });
			});
			cy.intercept('GET', PlexAccountPaths.refreshPlexAccountAccessEndpoint(accountId), (req) => {
				req.reply({ body: generateResultDTO([{
					plexAccountId: accountId, plexAccountName: `Account ${session}`,
					access: [{ plexServerId: serverId, plexServerName: `Access source ${session}`, isServerOffline: false, libraryRefreshFailed: false, state: PlexAccessState.Granted, libraryAccess: [] }],
				}]), ...headers });
			}).as('refreshAccess');

			cy.visit(route('/empty'));
			cy.document().then((original) => {
				for (const round of [1, 2]) {
					cy.getCy('account-selector-btn').click();
					cy.contains('Logout').click();
					cy.wait('@logout');
					cy.location('pathname').should('eq', '/login');
					cy.getCy('login-username-input').type(`session${round}`);
					cy.getCy('login-password-input').type('fixture-password', { log: false });
					cy.getCy('login-submit-button').click();
					cy.wait('@login');
					cy.location('pathname').should('eq', '/');
					cy.document().should('eq', original);
					cy.getCy('account-selector-btn').click();
					cy.getCy(`refresh-account-${accountId}-btn`).click();
					cy.wait('@refreshAccess');
					cy.getCy('refresh-account-access-dialog').should('have.length', 1).and('be.visible');
					cy.getCy(`access-dialog-title-server-${serverId}`).should('have.text', `Access source ${round}`);
					cy.getCy('refresh-account-access-dialog-hide-btn').click();
					cy.getCy('refresh-account-access-dialog').should('not.exist');
					cy.get('body').type('{esc}');
					cy.get('.app-bar .update-button').filter(':visible').click();
					cy.getCy('updatedialog-cy').should('have.length', 1).and('contain.text', `Release for session ${round}`);
					cy.getCy('updatedialog-cy').find('[data-cy="dialog-close-button"]').click();
					cy.getCy('updatedialog-cy').should('not.exist');
					cy.getCy('server-dialog-0').filter(':visible').first().click();
					cy.getCy('server-dialog-tab-3').click();
					cy.getCy('server-dialog-tab-content-3').find('[aria-label="Help"]').first().click();
					cy.getCy('q-card-dialog-cy').should('have.length', 1).and('contain.text', 'Enable this Plex server');
					cy.getCy('q-card-dialog-cy').contains('button', 'Close').click();
					cy.getCy('q-card-dialog-cy').should('not.exist');
					cy.getCy('server-dialog-close-btn').click();
					cy.getCy('server-dialog-cy').should('not.exist');
					cy.window().then((win) => {
						const progress = win['cypress-signalr-mock'].mocks.findLast((hub) => hub.name === 'progress');
						if (!progress) throw new Error('Missing current progress hub');
						progress.publish(MessageTypes.JobStatusUpdate, generateJobStatusUpdate({
							jobType: JobTypes.InspectPlexServerJob, jobStatus: JobStatus.Started, data: { plexServerIds: [serverId] },
						}));
						progress.publish(MessageTypes.JobStatusUpdate, generateJobStatusUpdate({
							jobType: JobTypes.CheckAllConnectionsStatusByPlexServerJob, jobStatus: JobStatus.Started,
							data: { plexServersWithConnectionIds: { [serverId]: [plexServerConnections[0]!.id] } },
							partial: { id: `connections-${round}` },
						}));
						cy.getCy('check-server-connection-dialog').should('not.exist');
						cy.getCy('background-activity-button').click();
						cy.getCy(JobTypes.CheckAllConnectionsStatusByPlexServerJob + 'activity-button').click();
						cy.getCy('check-server-connection-dialog-progress').should('have.attr', 'data-completed', 'false').then(() => {
							progress.publish(MessageTypes.ServerConnectionCheckStatusProgress, {
								plexServerId: serverId, plexServerConnectionId: plexServerConnections[0]!.id, completed: true, connectionSuccessful: true,
								message: 'Connected', statusCode: 200, retryAttemptCount: 0, retryAttemptIndex: 0, timeToNextRetry: 0,
							});
						});
					});
					cy.getCy('check-server-connection-dialog-progress').should('have.attr', 'data-completed', 'true');
					cy.getCy(`check-server-connections-dialog-result-text-success-${serverId}`).should('be.visible');
					cy.getCy('check-server-connection-dialog-hide-btn').click();
					cy.getCy('check-server-connection-dialog').should('not.exist');
					cy.get('@refreshAccess.all').should('have.length', round);
				}
			});
		});
	});
});
