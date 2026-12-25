import { route, headers } from '@fixtures';
import { DownloadPaths } from '@api-urls';
import { generateFailedResultDTO, generateResultDTO } from '@mock';
import { DownloadStatus, NotificationLevel, type DownloadTaskDTO, type DownloadTaskLogDTO } from '@dto';

const visible = (selector: string) => cy.getCy(selector).filter(':visible').first();

function log(id: number, message: string): DownloadTaskLogDTO {
	return { id, message, logLevel: NotificationLevel.Information, status: DownloadStatus.Downloading, createdAt: '2026-11-04T10:00:00Z' };
}

describe('Download details opening ownership', () => {
	let first: DownloadTaskDTO;
	let second: DownloadTaskDTO;
	const pending = new Map<string, () => void>();

	beforeEach(() => {
		cy.basePageSetup({
			seed: 116, isLoggedIn: true, plexAccountCount: 1, plexServerCount: 2,
			plexMovieLibraryCount: 1, movieDownloadTask: 1, setDownloadDetails: true,
		}).then(({ detailDownloadTasks }) => {
			const [firstTask, secondTask] = detailDownloadTasks;
			if (!firstTask || !secondTask) throw new Error('Expected two download tasks');
			first = { ...firstTask, fullTitle: 'First download details' };
			second = { ...secondTask, fullTitle: 'Second download details' };
			cy.intercept('GET', DownloadPaths.getDownloadTaskByGuidEndpoint(first.id), {
				statusCode: 200, body: generateResultDTO(first), ...headers,
			}).as('firstDetails');
			cy.intercept('GET', DownloadPaths.getDownloadTaskByGuidEndpoint(second.id), {
				statusCode: 200, body: generateResultDTO(second), ...headers,
			}).as('secondDetails');
			cy.intercept({ method: 'GET', pathname: `/api/Download/logs/${first.id}` }, {
				statusCode: 200, body: generateResultDTO([log(101, 'First download log')]), ...headers,
			}).as('firstLogs');
			cy.intercept({ method: 'GET', pathname: `/api/Download/logs/${second.id}` }, {
				statusCode: 200, body: generateResultDTO([log(202, 'Second download log')]), ...headers,
			}).as('secondLogs');
			// Keep periodic log polling from repairing a stale initial snapshot during the assertion.
			cy.clock(Date.now(), ['Date', 'setInterval', 'clearInterval']);
			cy.visit(route('/downloads'));
		});
	});

	afterEach(() => {
		pending.forEach((release) => release());
		pending.clear();
		if (Cypress.isBrowser({ family: 'chromium' })) {
			cy.then(() => Cypress.automation('remote:debugger:protocol', { command: 'Network.setCacheDisabled', params: { cacheDisabled: false } }));
		}
	});

	it('copies all persisted rows after switching tabs and leaves the clipboard alone on a failed export', () => {
		const rows = Array.from({ length: 57 }, (_, i) => log(i + 1, `Persisted entry ${i + 1}`));
		let attempts = 0;
		cy.then(() => {
			cy.intercept({ method: 'GET', pathname: `/api/Download/logs/${first.id}` }, (req) => {
				if (req.query.take) {
					req.alias = 'firstPage';
					req.reply({ body: generateResultDTO(rows.slice(0, 50)), ...headers });
				} else {
					req.alias = 'fullExport';
					attempts++;
					if (attempts === 3) {
						const { promise, resolve } = Promise.withResolvers<undefined>();
						pending.set('export', () => {
							pending.delete('export');
							resolve(undefined);
						});
						return promise.then(() => req.reply({ body: generateResultDTO(rows), ...headers }));
					}
					req.reply({ body: attempts === 1 ? generateFailedResultDTO() : generateResultDTO(rows), ...headers });
				}
			});
			visible(`column-actions-details-${first.id}`).click();
		});
		cy.wait('@firstPage');
		visible('download-details-dialog-tab-2').click();
		cy.window().then((win) => {
			const clipboard = cy.stub(win.navigator.clipboard, 'writeText').resolves();
			clipboard.onFirstCall().rejects(new Error('Clipboard denied'));
			cy.wrap(clipboard).as('clipboard');
		});
		cy.findByRole('button', { name: 'Copy all logs' }).click();
		cy.contains('Could not copy the full log history. Please retry.').should('be.visible');
		cy.get('@clipboard').should('not.have.been.called');
		cy.wait('@fullExport').its('request.query').should('deep.equal', { type: first.downloadTaskType, plexLibraryId: String(first.plexLibraryId), plexServerId: String(first.plexServerId) });
		cy.findByRole('button', { name: 'Copy all logs' }).click();
		cy.get('@clipboard').should('have.been.calledOnce');
		cy.contains('Logs copied to clipboard').should('not.exist');
		cy.findByRole('button', { name: 'Copy all logs' }).click();
		cy.wrap(null).should(() => expect(pending.has('export')).to.equal(true));
		visible('download-details-dialog-tab-1').click();
		visible('download-details-dialog-tab-content-1').should('be.visible');
		cy.getCy('download-details-dialog-tab-content-2').should('not.exist');
		cy.then(() => pending.get('export')!());
		cy.contains('Logs copied to clipboard').should('be.visible');
		cy.get('@clipboard').should('have.been.calledTwice').its('lastCall.args.0').should((text) => {
			expect(String(text).split('\n').map((line) => line.slice(line.indexOf('Persisted entry')))).to.deep.equal(rows.map((row) => row.message));
		});
	});

	for (const firstResponse of ['snapshot', 'poll'] as const) {
		it(`merges overlapping initial log reads when the ${firstResponse} arrives first`, () => {
			// Chromium serializes identical cacheable GETs. Exercise both network completions independently.
			if (Cypress.isBrowser({ family: 'chromium' })) {
				cy.then(() => Cypress.automation('remote:debugger:protocol', { command: 'Network.setCacheDisabled', params: { cacheDisabled: true } }));
			}
			let reads = 0;
			cy.then(() => {
				cy.intercept({ method: 'GET', pathname: `/api/Download/logs/${first.id}` }, (req) => {
					const index = reads++;
					if (index > 1) {
						req.alias = 'afterMerge';
						req.reply({ body: generateResultDTO([]), ...headers });
						return;
					}
					const key = index === 0 ? 'snapshot' : 'poll';
					req.alias = key;
					const ids = index === 0 ? [101, 102] : [102, 103];
					const { promise, resolve } = Promise.withResolvers<undefined>();
					pending.set(key, () => {
						pending.delete(key);
						resolve(undefined);
					});
					return promise.then(() => req.reply({ body: generateResultDTO(ids.map((id) => log(id, `row ${id}`))), ...headers, headers: { ...headers.headers, 'cache-control': 'no-store' } }));
				});
				visible(`column-actions-details-${first.id}`).click();
			});
			visible('download-details-dialog-tab-2').click();
			visible('download-details-dialog-tab-content-2').findByRole('button', { name: 'Copy all logs' }).should('be.visible');
			cy.wrap(null).should(() => expect(reads).to.equal(1));
			cy.tick(1000);
			cy.wrap(null).should(() => expect([...pending.keys()]).to.deep.equal(['snapshot', 'poll']));
			cy.then(() => pending.get(firstResponse)!());
			cy.wait(`@${firstResponse}`);
			cy.contains(firstResponse === 'snapshot' ? 'row 101' : 'row 103').should('be.visible');
			cy.contains(firstResponse === 'snapshot' ? 'row 103' : 'row 101').should('not.exist');
			const lastResponse = firstResponse === 'snapshot' ? 'poll' : 'snapshot';
			cy.then(() => pending.get(lastResponse)!());
			cy.wait(`@${lastResponse}`);
			cy.get('.logs-panel .log-row').should('have.length', 3);
			for (const id of [101, 102, 103]) cy.get(`[id="download-log-entry-${id}"]`).should('have.length', 1);
			cy.tick(1000);
			cy.wait('@afterMerge').its('request.query.sinceId').should('equal', '103');
		});
	}

	it('does not poll the kept-alive hidden tab, even after a pending response, and catches up on return', () => {
		let reads = 0;
		const started = Promise.withResolvers<undefined>();
		const released = Promise.withResolvers<undefined>();
		cy.then(() => {
			cy.intercept({ method: 'GET', pathname: `/api/Download/logs/${first.id}` }, (req) => {
				reads++;
				if (reads === 2) {
					req.alias = 'hiddenResponse';
					started.resolve(undefined);
					return released.promise.then(() => req.reply({ body: generateResultDTO([log(102, 'While hidden')]), ...headers }));
				}
				req.reply({ body: generateResultDTO(reads === 1 ? [log(101, 'Before hiding')] : [log(102, 'While hidden'), log(103, 'Caught up')]), ...headers });
			});
			visible(`column-actions-details-${first.id}`).click();
		});
		visible('download-details-dialog-tab-2').click();
		cy.contains('Before hiding').should('be.visible');
		cy.tick(1000);
		cy.then(() => started.promise);
		visible('download-details-dialog-tab-1').click();
		visible('download-details-dialog-tab-content-1').should('be.visible');
		cy.getCy('download-details-dialog-tab-content-2').should('not.exist');
		cy.then(() => released.resolve(undefined));
		cy.wait('@hiddenResponse');
		cy.tick(10000);
		cy.then(() => expect(reads).to.equal(2));
		visible('download-details-dialog-tab-2').click();
		cy.contains('Caught up').should('be.visible');
		cy.get('.logs-panel .log-row').should('have.length', 3);
		cy.then(() => expect(reads).to.equal(3));
	});

	it('keeps logs on failed deletion and rejects a delayed poll after successful deletion', () => {
		const started = Promise.withResolvers<undefined>();
		const released = Promise.withResolvers<undefined>();
		let deleted = false;
		let deleteAttempts = 0;
		let held = false;
		cy.then(() => {
			const pathname = `/api/Download/logs/${first.id}`;
			cy.intercept({ method: 'GET', pathname }, (req) => {
				if (deleted) return req.reply({ body: generateResultDTO(req.query.sinceId ? [] : [log(104, 'New after clear')]), ...headers });
				if (req.query.sinceId && !held) {
					held = true;
					req.alias = 'oldPoll';
					started.resolve(undefined);
					return released.promise.then(() => req.reply({ body: generateResultDTO([log(102, 'Deleted delayed log')]), ...headers }));
				}
				req.reply({ body: generateResultDTO(req.query.sinceId ? [] : [log(101, 'Original log')]), ...headers });
			});
			cy.intercept({ method: 'DELETE', pathname }, (req) => {
				if (++deleteAttempts === 1) return req.reply({ statusCode: 503, body: generateFailedResultDTO({ statusCode: 503 }), ...headers });
				deleted = true;
				req.reply({ body: generateResultDTO(1), ...headers });
			}).as('deleteLogs');
			visible(`column-actions-details-${first.id}`).click();
		});
		visible('download-details-dialog-tab-2').click();
		cy.contains('Original log').should('be.visible');
		const clear = () => {
			cy.findByRole('button', { name: 'Delete all logs' }).click();
			visible('confirmation-dialog-confirmation-button').click();
			return cy.wait('@deleteLogs');
		};
		clear().its('response.statusCode').should('eq', 503);
		cy.contains('.q-notification', 'Could not confirm log deletion. Reopen the download details').should('be.visible');
		cy.contains('Original log').should('be.visible');
		cy.contains('Logs deleted').should('not.exist');
		cy.tick(1000);
		cy.then(() => started.promise);
		cy.get('@deleteLogs.all').should('have.length', 1);
		clear().its('response.statusCode').should('eq', 200);
		cy.contains('.q-notification', 'Logs deleted').should('be.visible');
		cy.then(() => released.resolve(undefined));
		cy.wait('@oldPoll').its('request.query.sinceId').should('eq', '101');
		cy.tick(1000);
		cy.contains('New after clear').should('be.visible');
		cy.get('.logs-panel').should('not.contain.text', 'Original log').and('not.contain.text', 'Deleted delayed log');
	});

	it('Should preserve the current details after a closed request finishes and recover a later failed opening', () => {
		cy.intercept('GET', DownloadPaths.getDownloadTaskByGuidEndpoint(first.id), (request) => {
			const { promise, resolve } = Promise.withResolvers<undefined>();
			pending.set('details', () => {
				pending.delete('details');
				request.reply({ statusCode: 200, body: generateResultDTO(first), ...headers });
				resolve(undefined);
			});
			return promise;
		}).as('staleDetails');

		visible(`column-actions-details-${first.id}`).click();
		cy.wrap(null).should(() => expect(pending.has('details')).to.equal(true));
		cy.get('body').type('{esc}');
		cy.get('.q-dialog').should('not.exist');
		visible(`column-actions-details-${second.id}`).click();
		cy.wait('@secondDetails');
		cy.wait('@secondLogs').its('request.query').should('include', {
			type: second.downloadTaskType, plexServerId: String(second.plexServerId),
			plexLibraryId: String(second.plexLibraryId), take: '50',
		});
		visible('download-details-dialog-title').should('have.text', second.fullTitle);

		cy.then(() => pending.get('details')!());
		cy.wait('@staleDetails');
		visible('download-details-dialog-title').should('have.text', second.fullTitle);
		visible('download-details-dialog-file-name').should('contain.text', second.fileName);
		visible('download-details-dialog-status').should('contain.text', second.status);
		cy.get('@secondLogs.all').should('have.length', 1);
		cy.get('@firstLogs.all').should('have.length', 0);
		visible('dialog-close-button').click();
		cy.get('.q-dialog').should('not.exist');

		cy.intercept({ method: 'GET', pathname: `/api/Download/detail/${second.id}`, times: 1 }, {
			statusCode: 404,
			body: generateFailedResultDTO({ statusCode: 404, errors: [{ message: 'Current task unavailable', metadata: {}, reasons: [] }] }),
			...headers,
		}).as('missingDetails');
		visible(`column-actions-details-${second.id}`).click();
		cy.wait('@missingDetails').its('response.statusCode').should('eq', 404);
		cy.getCy('alert-dialog').should('not.exist');
		cy.get('body').type('{esc}');
		cy.get('.q-dialog').should('not.exist');
		visible(`column-actions-details-${second.id}`).click();
		cy.wait(['@secondDetails', '@secondLogs']);
		visible('download-details-dialog-title').should('have.text', second.fullTitle);
		visible('download-details-dialog-destination-path').should('contain.text', second.destinationDirectory);
		cy.contains('Current task unavailable').should('not.exist');
	});

	it('Should display only the current initial logs when the previous opening returns its logs last', () => {
		cy.intercept({ method: 'GET', pathname: `/api/Download/logs/${first.id}` }, (request) => {
			const { promise, resolve } = Promise.withResolvers<undefined>();
			pending.set('logs', () => {
				pending.delete('logs');
				request.reply({ statusCode: 200, body: generateResultDTO([log(999, 'Wrong first download log')]), ...headers });
				resolve(undefined);
			});
			return promise;
		}).as('staleLogs');

		visible(`column-actions-details-${first.id}`).click();
		cy.wait('@firstDetails');
		visible('download-details-dialog-title').should('have.text', first.fullTitle);
		cy.wrap(null).should(() => expect(pending.has('logs')).to.equal(true));
		visible('dialog-close-button').click();
		cy.get('.q-dialog').should('not.exist');
		visible(`column-actions-details-${second.id}`).click();
		cy.wait(['@secondDetails', '@secondLogs']);
		cy.then(() => pending.get('logs')!());
		cy.wait('@staleLogs');

		visible('download-details-dialog-title').should('have.text', second.fullTitle);
		visible('download-details-dialog-tab-2').click();
		visible('download-details-dialog-tab-content-2').should('contain.text', 'Second download log');
		visible('download-details-dialog-tab-content-2').should('not.contain.text', 'Wrong first download log');
		cy.get('@secondLogs.all').should('have.length', 1);
	});

	it('Should expose named keyboard controls and keep log deletion behind confirmation', () => {
		cy.intercept({ method: 'GET', pathname: `/api/Download/logs/${first.id}` }, {
			statusCode: 200, body: generateResultDTO([log(101, 'Older toolbar log'), log(102, 'Newer toolbar log')]), ...headers,
		}).as('toolbarLogs');
		cy.intercept({ method: 'DELETE', pathname: `/api/Download/logs/${first.id}` }, {
			statusCode: 200, body: generateResultDTO(null), ...headers,
		}).as('deleteLogs');
		visible(`column-actions-details-${first.id}`).click();
		cy.wait(['@firstDetails', '@toolbarLogs']);
		visible('download-details-dialog-tab-2').click();

		cy.findByRole('button', { name: 'Copy all logs' }).should('be.visible');
		cy.get('.logs-panel .log-row').first().should('contain.text', 'Older toolbar log');
		cy.findByRole('button', { name: 'Oldest first' }).focus();
		cy.focused().type('{enter}');
		cy.findByRole('button', { name: 'Newest first' }).should('be.visible');
		cy.get('.logs-panel .log-row').first().should('contain.text', 'Newer toolbar log');

		cy.findByRole('button', { name: 'Filter by log level' }).focus();
		cy.focused().type('{enter}');
		cy.get('.q-menu').filter(':visible').should('be.visible');
		cy.get('body').type('{esc}');
		cy.get('.q-menu').should('not.exist');

		cy.findByRole('button', { name: 'Delete all logs' }).focus();
		cy.focused().type('{enter}');
		visible('confirmation-dialog').should('contain.text', 'Are you sure you want to delete all logs for this download task?');
		cy.get('@deleteLogs.all').should('have.length', 0);
		visible('confirmation-dialog').findByRole('button', { name: 'Cancel' }).focus();
		cy.focused().type('{enter}');
		cy.getCy('confirmation-dialog').should('not.exist');
		cy.get('@deleteLogs.all').should('have.length', 0);
		visible('download-details-dialog-tab-content-2').should('contain.text', 'Newer toolbar log');

		cy.findByRole('button', { name: 'Delete all logs' }).focus();
		cy.focused().type('{enter}');
		visible('confirmation-dialog').findByRole('button', { name: 'Confirm' }).focus();
		cy.focused().type('{enter}');
		cy.wait('@deleteLogs').its('request.query').should('include', {
			type: first.downloadTaskType, plexServerId: String(first.plexServerId),
			plexLibraryId: String(first.plexLibraryId),
		});
		visible('download-details-dialog-tab-content-2').should('contain.text', 'No logs found for this download task.');
	});
});
