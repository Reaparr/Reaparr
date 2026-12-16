import { route } from '@fixtures';
import { UpdatePaths } from '@api-urls';
import { generateFailedResultDTO, generateResultDTO } from '@mock';
import { MessageTypes, RefreshDataType } from '@dto';

describe('Desktop update availability refresh', () => {
	beforeEach(() => {
		cy.hubClear();
		// The mock package may retain an older document after navigation.
		Cypress.Commands.overwrite('hubPublish', (_original, hubName, messageType, payload) =>
			cy.window().then((autWindow) => {
				const hub = autWindow['cypress-signalr-mock']?.mocks.find((mock) => mock.name === hubName);
				if (!hub) {
					throw new Error(`SignalR mock hub ${hubName} is not ready in the current page`);
				}
				hub.publish(messageType, payload);
			}),
		);
		cy.intercept({ url: '**/api/**', middleware: true }, (request) => {
			request.on('before:response', (response) => {
				response.headers['access-control-expose-headers'] = 'X-Reaparr-Platform, X-Reaparr-Version';
				response.headers['x-reaparr-platform'] = 'desktop';
			});
		});
	});

	it('Should check once and show the published version and release notes', () => {
		const availableUpdate = {
			currentVersion: '1.0.0',
			newestVersion: '1.0.1',
			isUpdateAvailable: true,
			releaseNotes: [{
				version: '1.0.1',
				releaseDate: '2026-10-18T00:00:00Z',
				notes: 'SignalR refresh browser coverage',
				isDevRelease: false,
			}],
		};
		const [releaseNote] = availableUpdate.releaseNotes;
		if (!releaseNote) {
			throw new Error('Expected update response to contain a release note');
		}
		const noUpdate = {
			currentVersion: '1.0.0',
			newestVersion: '1.0.0',
			isUpdateAvailable: false,
			releaseNotes: [],
		};
		let checkCalls = 0;

		cy.basePageSetup({ isLoggedIn: true, plexAccountCount: 0, plexServerCount: 0 }).then(() => {
			cy.intercept('GET', UpdatePaths.checkForUpdateEndpoint(), (request) => {
				checkCalls++;
				request.reply({
					statusCode: 200,
					body: generateResultDTO(checkCalls === 1 ? noUpdate : availableUpdate),
				});
			}).as('checkUpdate');

			cy.visit(route('/settings/ui'));
			cy.wait('@checkUpdate');
			cy.getPageData();
			cy.then(() => expect(checkCalls).to.equal(1));
			cy.getCy('update-version').should('not.exist');
			cy.intercept('POST', UpdatePaths.downloadUpdateEndpoint()).as('downloadAttempt');
			cy.intercept('POST', UpdatePaths.applyUpdateEndpoint()).as('applyAttempt');
			cy.getCy('update-button').should('have.attr', 'aria-label', 'Reaparr updates');
			cy.getCy('update-button').click();
			cy.getCy('update-status').should('have.text', 'You\'re up to date');
			cy.getCy('updatedialog-cy').contains('button', 'Download').should('be.disabled');
			cy.getCy('updatedialog-cy').find('[data-cy="dialog-close-button"]').click();
			cy.get('@downloadAttempt.all').should('be.empty');
			cy.get('@applyAttempt.all').should('be.empty');

			cy.clock().as('updateClock');
			cy.hubPublish('notifications', MessageTypes.RefreshNotification, RefreshDataType.UpdateAvailable);
			cy.tick(250);
			cy.wait('@checkUpdate').its('response.body.value').should('deep.equal', availableUpdate);
			cy.then(() => expect(checkCalls).to.equal(2));
			cy.get('@updateClock').invoke('restore');

			cy.getCy('update-button').should(($button) => {
				const button = $button.get(0)!;
				const view = button.ownerDocument.defaultView!;
				const reducedMotion = view.matchMedia('(prefers-reduced-motion: reduce)').matches;
				expect(view.getComputedStyle(button).animationName).to.equal(reducedMotion ? 'none' : 'update-button-pulse');
				expect($button.find('.q-badge')).to.have.length(0);
			});
			cy.getCy('update-version').should('be.visible').and('contain.text', availableUpdate.newestVersion);
			cy.getCy('update-button').click();
			cy.getCy('updatedialog-cy').should('be.visible').within(() => {
				cy.get('.update-dialog__tab-version').should('have.length', 1).and('have.text', availableUpdate.newestVersion);
				cy.get('.update-dialog__notes').should('contain.text', releaseNote.notes);
				cy.getCy('update-changelog').should('have.attr', 'href', 'https://www.reaparr.rocks/changelog?utm_source=reaparr&utm_medium=app&utm_campaign=product_help&utm_content=update_dialog');
				cy.contains('button', 'Download').should('be.visible');
			});
		});
	});

	it('Should show the target version of an available update without release notes', () => {
		const availableUpdate = {
			currentVersion: '1.0.0',
			newestVersion: '1.0.2',
			isUpdateAvailable: true,
			releaseNotes: [],
		};
		cy.basePageSetup({ isLoggedIn: true, plexAccountCount: 0, plexServerCount: 0 }).then(() => {
			cy.intercept('GET', UpdatePaths.checkForUpdateEndpoint(), {
				statusCode: 200, body: generateResultDTO(availableUpdate),
			}).as('checkUpdate');
			cy.visit(route('/settings/ui'));
			cy.wait('@checkUpdate');
			cy.getPageData();
			cy.getCy('update-version').should('be.visible').and('contain.text', availableUpdate.newestVersion).click();

			cy.getCy('updatedialog-cy').should('be.visible').within(() => {
				cy.get('.update-dialog__title-versions').should('contain.text', availableUpdate.newestVersion).and('not.contain.text', '?');
				cy.get('.update-dialog__tab-version').should('not.exist');
				cy.get('.update-dialog__notes').should('not.exist');
				cy.contains('button', 'Download').should('be.visible').and('not.be.disabled');
			});
		});
	});
});

describe('Docker dev update checks', () => {
	it('Should distinguish a failed check, retain a known update and clear the badge after recovery', () => {
		const currentVersion = '0.41.0-dev.9';
		const newestVersion = '0.41.0-dev.11';
		const update = {
			currentVersion, newestVersion, isUpdateAvailable: true,
			releaseNotes: [
				{ version: `v${newestVersion}`, releaseDate: '2026-12-05T22:14:08Z', notes: 'Dev release notes', isDevRelease: true, releaseUrl: `https://github.com/Reaparr/Reaparr/releases/tag/v${newestVersion}` },
				{ version: 'v0.41.0-dev.10', releaseDate: '2026-12-04T14:58:49Z', notes: 'Earlier changes', isDevRelease: true, releaseUrl: 'https://github.com/Reaparr/Reaparr/releases/tag/v0.41.0-dev.10' },
			],
		};
		const responses = [
			{ statusCode: 429, body: generateFailedResultDTO({ statusCode: 429 }) },
			{ statusCode: 200, body: generateResultDTO(update) },
			{ statusCode: 500, body: generateFailedResultDTO({ statusCode: 500 }) },
			{ statusCode: 200, body: generateResultDTO({ currentVersion, newestVersion: currentVersion, isUpdateAvailable: false, releaseNotes: [] }) },
		];
		cy.intercept({ url: '**/api/**', middleware: true }, (request) => {
			request.on('before:response', (response) => {
				response.headers['access-control-expose-headers'] = 'X-Reaparr-Platform, X-Reaparr-Version';
				response.headers['x-reaparr-platform'] = 'docker';
				response.headers['x-reaparr-version'] = currentVersion;
			});
		});
		cy.basePageSetup({ isLoggedIn: true, plexAccountCount: 0, plexServerCount: 0 }).then(() => {
			const retry = Promise.withResolvers<undefined>();
			cy.intercept('GET', UpdatePaths.checkForUpdateEndpoint(), (request) => {
				const response = responses.shift();
				if (!response) throw new Error('Unexpected update check');
				if (response.body.isSuccess && responses.length === 2) return retry.promise.then(() => request.reply(response));
				request.reply(response);
			}).as('checkUpdate');
			cy.visit(route('/settings/ui'));
			cy.wait('@checkUpdate');
			cy.getPageData();
			cy.getCy('update-button').click();
			cy.getCy('update-status').should('have.text', 'Unable to check for updates');
			cy.getCy('update-error').should('contain.text', 'too many requests');
			cy.getCy('updatedialog-cy').should('not.contain.text', 'Latest: ?');
			cy.getCy('check-for-updates').contains('Retry').click();
			cy.getCy('update-status').should('have.text', 'Checking for updates…');
			cy.getCy('check-for-updates').should('be.disabled');
			cy.then(() => retry.resolve(undefined));
			cy.wait('@checkUpdate');
			cy.getCy('update-error').should('not.exist');
			cy.getCy('updatedialog-cy').should('contain.text', currentVersion).and('contain.text', newestVersion);
			cy.getCy('update-changelog').should('have.attr', 'href', 'https://www.reaparr.rocks/changelog?utm_source=reaparr&utm_medium=app&utm_campaign=product_help&utm_content=update_dialog');
			cy.getCy('updatedialog-cy').contains('button', 'Download Update').should('not.exist');
			cy.get('.update-dialog__tab-version').should('have.length', 2).last().click();
			cy.get('.update-dialog__notes').should('contain.text', 'Earlier changes');
			cy.getCy('selected-release').should('have.attr', 'href', 'https://github.com/Reaparr/Reaparr/releases/tag/v0.41.0-dev.10');
			cy.get('.update-dialog__tab-version').first().click();
			cy.get('.update-dialog__notes').should('contain.text', 'Dev release notes');
			cy.getCy('dialog-close-button').filter(':visible').click();
			cy.getCy('update-version').should('be.visible').and('contain.text', newestVersion);
			cy.viewport(390, 844);
			cy.getCy('mobile-update-badge').should('be.visible');
			cy.getCy('more-actions').click();
			cy.getCy('update-menu-item').should('be.visible').and('contain.text', newestVersion).click();
			cy.getCy('check-for-updates').contains('Check for updates').click();
			cy.wait('@checkUpdate');
			cy.getCy('update-error').should('contain.text', 'last known update');
			cy.getCy('updatedialog-cy').should('contain.text', newestVersion).and('contain.text', 'Dev release notes');
			cy.getCy('check-for-updates').click();
			cy.wait('@checkUpdate');
			cy.getCy('update-error').should('not.exist');
			cy.getCy('update-status').should('have.text', 'You\'re up to date');
			cy.getCy('dialog-close-button').filter(':visible').click();
			cy.getCy('mobile-update-badge').should('not.exist');
			cy.get('@checkUpdate.all').should('have.length', 4);
		});
	});
});
