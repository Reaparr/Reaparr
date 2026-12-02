import { route } from '@fixtures';
import { DebugPaths } from '@api-urls';
import { generateResultDTO } from '@mock';
import { LogSeverity, type LiveLogEventDTO } from '@dto';

describe('Live log history refresh', () => {
	beforeEach(() => {
		cy.hubClear();
		// Publish to the current app document rather than the mock package's retained window.
		Cypress.Commands.overwrite('hubPublish', (_original, hubName, messageType, payload) =>
			cy.window().then((autWindow) => {
				const hub = autWindow['cypress-signalr-mock']?.mocks.find((mock) => mock.name === hubName);
				if (!hub) {
					throw new Error(`SignalR mock hub ${hubName} is not ready in the current page`);
				}
				hub.publish(messageType, payload);
			}),
		);
	});

	it('displays the next calendar day for a log instant in the configured time zone', () => {
		cy.basePageSetup({
			isLoggedIn: true, plexAccountCount: 0, plexServerCount: 0,
			override: { settings: (settings) => ({ ...settings, dateTimeSettings: {
				...settings.dateTimeSettings, timeZone: 'Asia/Tokyo', timeFormat: 'HH:mm:ss', shortDateFormat: 'yyyy-MM-dd',
			} }) },
		});
		cy.intercept('GET', DebugPaths.getAllLogsEndpoint(), { body: generateResultDTO([
			{ sequence: 10, timestamp: '2026-10-18T22:13:00Z', level: LogSeverity.Information, message: 'Local midnight boundary' },
		]) });
		cy.visit(route('/settings/logs'));
		cy.contains('.live-log-viewer__row', 'Local midnight boundary').find('.live-log-viewer__timestamp')
			.should('have.text', '07:13:00 - 2026-10-19');
	});

	it('copies selected events across searches in the displayed order and clears their selection', () => {
		cy.basePageSetup({ isLoggedIn: true, plexAccountCount: 0, plexServerCount: 0 });
		const event = { timestamp: '2026-10-18T12:00:00Z', level: LogSeverity.Error };
		cy.intercept('GET', DebugPaths.getAllLogsEndpoint(), { body: generateResultDTO([
			{ ...event, sequence: 10, message: 'First error' }, { ...event, sequence: 11, message: 'Retry outcome' },
		]) });
		cy.visit(route('/settings/logs'));
		cy.window().then((win) => cy.wrap(cy.stub(win.navigator.clipboard, 'writeText').resolves()).as('clipboard'));
		cy.get('.live-log-viewer__entry-checkbox[aria-label$=" 10"]').click();
		cy.getCy('live-log-viewer').find('input[type="text"]').filter(':visible').first().type('Retry');
		cy.get('.live-log-viewer__message').should('have.length', 1);
		cy.get('.live-log-viewer__entry-checkbox[aria-label$=" 11"]').click();
		cy.getCy('live-log-viewer').find('button').filter(':has(.mdi-sort-ascending)').click();
		cy.contains('button', 'Copy selected (2)').click();
		cy.get('@clipboard').should('have.been.calledOnce').its('firstCall.args.0').should('match', /Retry outcome[\s\S]*First error/);
		cy.getCy('live-log-viewer').find('button').filter(':has(.mdi-delete-sweep)').click();
		cy.contains('button', 'Copy selected').should('not.exist');
	});

	it('Should show each event once after overlapping snapshots while preserving separate same-text events', () => {
		cy.basePageSetup({ isLoggedIn: true, plexAccountCount: 0, plexServerCount: 0 }).then(() => {
			const cached: LiveLogEventDTO = {
				sequence: 100,
				timestamp: '2026-10-18T12:00:00Z',
				level: LogSeverity.Information,
				message: 'Library sync started',
			};
			const firstLive: LiveLogEventDTO = { ...cached, sequence: 101, message: 'Library sync finished' };
			const secondLive: LiveLogEventDTO = { ...firstLive, sequence: 102 };
			let snapshot = [cached];
			cy.intercept('GET', DebugPaths.getAllLogsEndpoint(), (request) => {
				request.alias = snapshot.length === 1 ? 'initialLogs' : 'refreshedLogs';
				request.reply({ statusCode: 200, body: generateResultDTO(snapshot) });
			});

			cy.visit(route('/settings/logs'));
			cy.wait('@initialLogs').its('response.statusCode').should('equal', 200);
			cy.getCy('live-log-viewer').find('.live-log-viewer__message').should('have.length', 1)
				.and('have.text', 'Library sync started');
			cy.hubPublish('logs', 'LogEvent', firstLive);
			cy.hubPublish('logs', 'LogEvent', secondLive);
			cy.getCy('live-log-viewer').find('.live-log-viewer__message').should('have.length', 3);
			cy.getCy('live-log-viewer').find('.live-log-viewer__entry-checkbox').should(($entries) => {
				expect([...$entries].map((entry) => entry.getAttribute('aria-label')?.split(' ').pop())).to.deep.equal([
					'100', '101', '102',
				]);
			});

			cy.then(() => {
				snapshot = [cached, firstLive];
			});
			cy.getCy('live-log-viewer').find('button').filter(':has(.mdi-refresh)').click();
			cy.wait('@refreshedLogs').its('response.body.value').should('have.length', 2);
			cy.getCy('live-log-viewer').find('.live-log-viewer__message').should('have.length', 3);
			cy.getCy('live-log-viewer').find('button').filter(':has(.mdi-refresh)').click();
			cy.wait('@refreshedLogs').its('response.body.value').should('have.length', 2);
			cy.getCy('live-log-viewer').find('.live-log-viewer__message').should(($messages) => {
				expect([...$messages].map((entry) => entry.textContent)).to.deep.equal([
					'Library sync started', 'Library sync finished', 'Library sync finished',
				]);
			});

			cy.then(() => {
				snapshot = [cached, firstLive, secondLive];
			});
			cy.reload();
			cy.wait('@refreshedLogs').its('response.body.value').should('have.length', 3);
			cy.getCy('live-log-viewer').find('.live-log-viewer__message').should(($messages) => {
				expect([...$messages].map((entry) => entry.textContent)).to.deep.equal([
					'Library sync started', 'Library sync finished', 'Library sync finished',
				]);
			});
		});
	});
});
