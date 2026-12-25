import { headers } from '@fixtures';
import { PlexServerConnectionPaths } from '@api-urls';
import { generateFailedResultDTO, generateResultDTO } from '@mock';
import type { PlexServerStatusDTO } from '@dto';

describe('First manual server connection check', () => {
	it('keeps test identity with the current draft and allows an untested address to be saved', () => {
		cy.basePageSetup({ plexAccountCount: 1, plexServerCount: 1 }).then(({ plexServers, plexServerConnections }) => {
			const server = plexServers[0]!;
			const delayed = Promise.withResolvers<undefined>();
			const started = Promise.withResolvers<undefined>();
			const processed = Promise.withResolvers<undefined>();
			cy.intercept('POST', PlexServerConnectionPaths.validatePlexServerConnectionEndpoint(), (req) => {
				const a = req.body.url === 'http://a.example';
				req.alias = a ? 'testDraftA' : 'testDraftB';
				const reply = () => req.reply({ body: generateResultDTO({ machineIdentifier: a ? 'identity-a' : 'identity-b', version: '1' }), ...headers });
				if (!a) return reply();
				started.resolve(undefined);
				return delayed.promise.then(reply);
			});
			cy.intercept('POST', PlexServerConnectionPaths.createPlexServerConnectionEndpoint(), (req) => {
				expect(req.body.url).to.equal('http://c.example');
				req.reply({ statusCode: 201, body: generateResultDTO({ ...plexServerConnections[0], ...req.body, id: 987, isCustom: true }), ...headers });
			}).as('createDraft');
			cy.visitEmptyPage();
			cy.window().then((win) => {
				const xhr = win.XMLHttpRequest.prototype;
				const send = xhr.send;
				cy.stub(xhr, 'send').callsFake(function (this: XMLHttpRequest, body?: Parameters<XMLHttpRequest['send']>[0]) {
					if (body === JSON.stringify({ url: 'http://a.example' })) {
						this.addEventListener('loadend', () => {
							// Let Axios, RxJS, and Vue finish processing the response before inspecting the DOM.
							win.setTimeout(() => processed.resolve(undefined), 0);
						}, { once: true });
					}
					send.call(this, body);
				});
			});
			cy.getCy(`server-drawer-item-${server.id}`).filter(':visible').first().closest('.q-item').find('[data-cy^="server-dialog-"]').click();
			cy.getCy('server-dialog-tab-2').click();
			cy.contains('button', 'Add connection').click();
			cy.getCy('draft-connection-url').type('http://a.example');
			cy.getCy('validation-button').filter(':visible').click();
			cy.then(() => started.promise);
			cy.getCy('draft-connection-url').clear().type('http://b.example');
			cy.getCy('validation-button').filter(':visible').click();
			cy.getCy('draft-connection-identity').should('have.value', 'identity-b');
			cy.then(() => delayed.resolve(undefined));
			cy.wait('@testDraftA').its('response.body.value.machineIdentifier').should('eq', 'identity-a');
			cy.then(() => processed.promise);
			cy.getCy('draft-connection-identity').should('have.value', 'identity-b');
			cy.getCy('draft-connection-url').clear().type('http://c.example');
			cy.getCy('draft-connection-identity').should('not.exist');
			cy.contains('button', 'Create Connection').click();
			cy.wait('@createDraft');
			cy.contains('.server-connection-row', 'http://c.example').should('be.visible');
		});
	});

	it('shows a terminal result when a connection disappeared or the server has no connections', () => {
		cy.basePageSetup({
			seed: 80770, plexAccountCount: 1, plexServerCount: 2, maxServerConnections: 1,
			override: { plexServerConnections: (connections) => connections.slice(0, 1) },
		}).then(({ plexServers, plexServerConnections }) => {
			const connection = plexServerConnections[0]!;
			const emptyServer = plexServers.find((server) => server.id !== connection.plexServerId)!;
			cy.intercept('GET', PlexServerConnectionPaths.checkConnectionStatusByIdEndpoint(connection.id), {
				statusCode: 404, body: generateFailedResultDTO({ statusCode: 404 }), ...headers,
			}).as('missingConnection');
			cy.intercept('GET', PlexServerConnectionPaths.checkAllConnectionsStatusByPlexServerEndpoint(emptyServer.id), {
				statusCode: 400, body: generateFailedResultDTO({ statusCode: 400 }), ...headers,
			}).as('emptyServer');
			cy.visitEmptyPage();
			cy.getCy(`server-drawer-item-${connection.plexServerId}`).filter(':visible').first()
				.closest('.q-item').find('[data-cy^="server-dialog-"]').click();
			cy.getCy('server-dialog-tab-2').click();
			cy.getCy(`check-connection-btn-${connection.id}`).click();
			cy.wait('@missingConnection');
			cy.getCy('check-server-connection-dialog-result').should('be.visible').and('contain.text', 'Could not check');
			cy.getCy('check-server-connection-dialog-progress').should('not.exist');
			cy.getCy('check-server-connection-dialog-hide-btn').click();
			cy.getCy('server-dialog-close-btn').click();
			cy.getCy(`server-drawer-item-${emptyServer.id}`).filter(':visible').first()
				.closest('.q-item').find('[data-cy^="server-dialog-"]').click();
			cy.getCy('server-dialog-tab-2').click();
			cy.getCy('check-all-connections-btn').click();
			cy.wait('@emptyServer');
			cy.getCy('check-server-connection-dialog-result').should('be.visible').and('contain.text', 'No Connections');
			cy.getCy('check-server-connection-dialog-progress').should('not.exist');
		});
	});

	it('updates an unchecked row immediately and displays a later failure without refreshing the connection list', () => {
		// Arrange
		cy.viewport(1280, 800);
		cy.basePageSetup({
			seed: 80770, plexAccountCount: 1, plexServerCount: 1, maxServerConnections: 1,
			override: { plexServerConnections: (connections) => connections.map((connection) => ({ ...connection, latestConnectionStatus: null })) },
		}).then(({ plexServerConnections }) => {
			const connection = plexServerConnections[0]!;
			let listReads = 0;
			let readsBeforeChecks = 0;
			let checks = 0;
			cy.intercept('GET', PlexServerConnectionPaths.getAllPlexServerConnectionsEndpoint(), (request) => {
				listReads++;
				request.reply({ statusCode: 200, body: generateResultDTO(plexServerConnections), ...headers });
			});
			cy.intercept('GET', PlexServerConnectionPaths.checkConnectionStatusByIdEndpoint(connection.id), (request) => {
				const connected = checks++ === 0;
				const status: PlexServerStatusDTO = {
					id: checks, plexServerId: connection.plexServerId, plexServerConnectionId: connection.id,
					isSuccessful: connected, lastChecked: '2026-10-20T12:00:00Z',
					statusCode: connected ? 200 : 503, statusMessage: connected ? 'Completed' : 'Unavailable',
				};
				connection.latestConnectionStatus = status;
				request.reply({ statusCode: 200, body: generateResultDTO(status), ...headers });
			}).as('manualCheck');
			cy.visitEmptyPage();
			cy.getCy('page-load-completed', { timeout: 20000 }).should('be.visible');
			cy.getCy(`server-drawer-item-${connection.plexServerId}`).filter(':visible').first()
				.closest('.q-item').find('[data-cy^="server-dialog-"]').click();
			cy.getCy('server-dialog-tab-2').click();
			const button = `check-connection-btn-${connection.id}`;
			const row = () => cy.getCy(button).closest('.server-connection-row');
			row().find('[data-cy="status-indicator-unchecked"]').should('be.visible').and('not.have.attr', 'negative');
			cy.then(() => {
				readsBeforeChecks = listReads;
			});

			// Act
			cy.getCy(button).click();
			cy.wait('@manualCheck').its('response.body.value.isSuccessful').should('eq', true);
			cy.getCy('check-server-connection-dialog-progress').should('have.attr', 'data-completed', 'false');
			cy.getCy('check-server-connection-dialog-hide-btn').click();
			cy.getCy('check-server-connection-dialog').should('not.exist');

			// Assert
			row().find('[data-cy="status-indicator-online"]').should('be.visible').and('have.attr', 'positive');
			cy.getCy(button).should('not.be.disabled');

			// Act
			cy.getCy(button).click();
			cy.wait('@manualCheck').its('response.body.value.isSuccessful').should('eq', false);
			cy.getCy('check-server-connection-dialog-hide-btn').click();
			cy.getCy('check-server-connection-dialog').should('not.exist');

			// Assert
			row().find('[data-cy="status-indicator-offline"]').should('be.visible').and('have.attr', 'negative');
			cy.getCy(button).should('not.be.disabled');
			cy.then(() => {
				expect(checks).to.equal(2);
				expect(listReads, 'no connection-list refresh is needed to display check results').to.equal(readsBeforeChecks);
			});
		});
	});
});
