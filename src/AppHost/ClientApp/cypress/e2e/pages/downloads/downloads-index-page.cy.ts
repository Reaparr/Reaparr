import { cloneDeep } from 'lodash-es';
import prettyBytes from 'pretty-bytes';
import { HubConnectionState } from '@microsoft/signalr';
import { route } from '@fixtures';
import { DownloadPaths, PlexMediaPaths, PlexServerPaths } from '@api-urls';
import { DownloadStatus, MessageTypes, PlexMediaType, RefreshDataType, type DownloadProgressDTO } from '@dto';
import { generateFailedResultDTO, generatePlexMedia, generateResultDTO, toDownloadPatchMessagePackTuple } from '@mock';

const getVisibleCy = (selector: string) => cy.getCy(selector).filter(':visible').first();

function installReconnectFixture(autWindow: Window) {
	const mocks: Window['cypress-signalr-mock']['mocks'] = [];
	mocks.push = (...hubs) => {
		for (const hub of hubs) {
			Object.assign(hub, { state: HubConnectionState.Connected });
			hub.onreconnected = (callback) => hub.on('FixtureReconnect', () => callback('fixture-connection'));
		}
		return Array.prototype.push.apply(mocks, hubs);
	};
	autWindow['cypress-signalr-mock'] = { mocks };
}

describe('Downloads page', () => {
	beforeEach(() => {
		cy.hubClear();
		// Publish to the current document after Cypress navigation or another spec's reload.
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

	it('Should only show an empty queue after a successful snapshot', () => {
		cy.basePageSetup({ seed: 47020, plexAccountCount: 1, plexServerCount: 1, isLoggedIn: true });
		const url = DownloadPaths.getAllDownloadTasksEndpoint();
		const held = Promise.withResolvers<undefined>();
		cy.intercept({ method: 'GET', url, times: 1 }, (request) => held.promise.then(() => {
			request.reply({ statusCode: 503, body: generateFailedResultDTO({ statusCode: 503 }) });
		})).as('failedSnapshot');
		cy.visit(route('/downloads'));
		cy.getCy('downloads-loading').should('be.visible');
		cy.getCy('downloads-empty').should('not.exist');
		cy.then(() => held.resolve(undefined));
		cy.wait('@failedSnapshot');
		cy.getCy('downloads-load-failed').should('contain.text', 'Could not load the download queue.');
		cy.getCy('downloads-empty').should('not.exist');
		cy.intercept('GET', url, { body: generateResultDTO({ downloads: [], patchSequenceByServer: {} }) }).as('retrySnapshot');
		cy.getCy('downloads-retry').click();
		cy.wait('@retrySnapshot');
		cy.getCy('downloads-empty').should('be.visible').and('contain.text', 'There are currently no downloads in progress');
		cy.getCy('downloads-load-failed').should('not.exist');
	});

	it('Should retry a server resume on mobile without starting paused files or changing another server', () => {
		cy.viewport(1280, 800);
		cy.basePageSetup({
			seed: 47024, plexAccountCount: 1, plexServerCount: 3, movieDownloadTask: 1, tvShowDownloadTask: 0, isLoggedIn: true,
		}).then((data) => {
			const server = data.plexServers[0]!;
			const other = data.plexServers[1]!;
			const disabled = data.plexServers[2]!;
			server.name = 'Living room media server';
			for (const item of data.plexServers) item.isDownloadsPausedByUser = true;
			disabled.isEnabled = false;
			const task = data.serverDownloadProgress[0]!.downloads[0]!;
			task.id = '2064ebed-9658-4ed1-89cc-8e27c49117df';
			task.status = DownloadStatus.Paused;
			const held = Promise.withResolvers<undefined>();
			let attempts = 0;
			cy.intercept('GET', DownloadPaths.getAllDownloadTasksEndpoint(), {
				body: generateResultDTO({ downloads: data.serverDownloadProgress, patchSequenceByServer: {} }),
			});
			cy.intercept(DownloadPaths.startDownloadTaskEndpoint(task.id)).as('startFile');
			cy.intercept('GET', PlexServerPaths.getAllPlexServersEndpoint(), (request) => {
				request.reply({ body: generateResultDTO(data.plexServers) });
			}).as('servers');
			cy.intercept('GET', PlexServerPaths.getPlexServerByIdEndpoint(server.id), (request) => {
				request.reply({ body: generateResultDTO(server) });
			}).as('refreshServer');
			cy.intercept('PUT', PlexServerPaths.resumePlexServerDownloadsEndpoint(server.id), (request) => {
				if (++attempts === 1) {
					return held.promise.then(() => {
						request.reply({ statusCode: 500, body: generateFailedResultDTO({ statusCode: 500 }) });
					});
				}
				server.isDownloadsPausedByUser = false;
				request.reply({ body: generateResultDTO(null) });
			}).as('resumeServer');

			cy.visit(route('/downloads'));
			cy.wait('@servers');
			const resume = `resume-server-${server.id}`;
			const otherResume = `resume-server-${other.id}`;
			cy.getCy(resume).should('be.visible').and('have.attr', 'aria-label', `Resume ${server.name}`);
			cy.contains('.download-server-header', disabled.name).should('contain.text', 'Paused');
			cy.getCy(`resume-server-${disabled.id}`).should('not.exist');
			cy.getCy(resume).click();
			cy.getCy(resume).should('be.disabled');
			cy.getCy(otherResume).should('not.be.disabled');
			cy.then(() => held.resolve(undefined));
			cy.wait('@resumeServer').its('response.statusCode').should('eq', 500);
			cy.wait('@refreshServer').its('response.body.value.isDownloadsPausedByUser').should('eq', true);
			cy.contains('.q-notification', `Could not confirm that downloads resumed on ${server.name}`).should('be.visible');
			cy.getCy(resume).closest('.download-server-header').should('contain.text', 'Paused');
			cy.getCy(`column-status-${task.id}`).should('be.visible').and('have.text', 'Paused');

			cy.viewport(390, 844);
			cy.getCy('download-mobile-list').should('be.visible');
			cy.getCy(resume).should('be.visible').and('not.be.disabled').click();
			cy.wait('@resumeServer').its('response.statusCode').should('eq', 200);
			cy.wait('@refreshServer').its('response.body.value.isDownloadsPausedByUser').should('eq', false);
			cy.getCy(resume).should('not.exist');
			cy.getCy(`column-status-${task.id}`).should('be.visible').and('have.text', 'Paused');
			cy.getCy(otherResume).should('not.be.disabled');
			cy.reload();
			cy.wait('@servers');
			cy.getCy(`column-status-${task.id}`).should('be.visible').and('have.text', 'Paused');
			cy.getCy(resume).should('not.exist');
			cy.getCy(otherResume).scrollIntoView().should('be.visible');
			cy.get('@resumeServer.all').should('have.length', 2);
			cy.get('@startFile.all').should('have.length', 0);
		});
	});

	it('Should explain a rejected Start on mobile and allow a manual retry after Resume', () => {
		cy.viewport(390, 844);
		cy.basePageSetup({ seed: 47029, plexAccountCount: 1, plexServerCount: 1, movieDownloadTask: 1, tvShowDownloadTask: 0, isLoggedIn: true }).then((data) => {
			data.settings.debugSettings.maskServerNames = true;
			data.settings.debugSettings.aliasServerNames = false;
			const server = data.plexServers[0]!;
			server.isDownloadsPausedByUser = true;
			const task = data.serverDownloadProgress[0]!.downloads[0]!;
			task.status = DownloadStatus.Paused;
			cy.intercept('GET', PlexServerPaths.getAllPlexServersEndpoint(), { body: generateResultDTO([server]) }).as('pausedServer');
			cy.intercept('GET', DownloadPaths.getAllDownloadTasksEndpoint(), {
				body: generateResultDTO({ downloads: data.serverDownloadProgress, patchSequenceByServer: {} }),
			}).as('pausedQueue');
			cy.intercept('PUT', PlexServerPaths.resumePlexServerDownloadsEndpoint(server.id), (request) => {
				server.isDownloadsPausedByUser = false;
				request.reply({ body: generateResultDTO(null) });
			}).as('resume');
			cy.intercept('GET', PlexServerPaths.getPlexServerByIdEndpoint(server.id), (request) => {
				request.reply({ body: generateResultDTO(server) });
			}).as('resumedServer');
			const held = Promise.withResolvers<undefined>();
			cy.intercept('PUT', DownloadPaths.startDownloadTaskEndpoint(task.id), (request) => {
				if (server.isDownloadsPausedByUser) {
					return held.promise.then(() => {
						request.reply({ statusCode: 400, body: generateFailedResultDTO({ statusCode: 400 }) });
					});
				}
				request.reply({ body: generateResultDTO(null) });
			}).as('start');

			cy.visit(route('/downloads'));
			cy.wait(['@pausedServer', '@pausedQueue']);
			cy.getCy('download-mobile-list').should('be.visible');
			cy.get('.download-server-header__title .title').should('have.text', '**MASKED**');
			cy.getCy(`column-status-${task.id}`).should('have.text', DownloadStatus.Paused);
			const start = `column-actions-start-${task.id}`;
			cy.getCy(start).should('be.visible').click();
			cy.getCy(start).find('.q-spinner').should('exist');
			cy.getCy(`column-actions-stop-${task.id}`).should('be.disabled');
			cy.then(() => held.resolve(undefined));
			cy.wait('@start').its('response.statusCode').should('eq', 400);
			cy.contains('.q-notification', 'Downloads are paused on **MASKED**. Resume downloads')
				.should('be.visible').and('not.contain.text', server.name);
			cy.getCy(start).find('.q-spinner').should('not.exist');
			cy.getCy(`column-actions-stop-${task.id}`).should('not.be.disabled');
			cy.getCy(`resume-server-${server.id}`).click();
			cy.wait(['@resume', '@resumedServer']);
			cy.getCy(`resume-server-${server.id}`).should('not.exist');
			cy.getCy(`column-status-${task.id}`).should('have.text', DownloadStatus.Paused);
			cy.get('@start.all').should('have.length', 1);
			cy.getCy(start).click();
			cy.wait('@start').its('response.statusCode').should('eq', 200);
			cy.hubPublish('download', MessageTypes.DownloadPatch, toDownloadPatchMessagePackTuple({
				serverId: server.id, sequence: 1, deletedIds: [], upserts: [{
					id: task.id, parentId: '', status: DownloadStatus.Downloading, percentage: 20,
					dataReceived: 20, dataTotal: 100, downloadSpeed: 10, timeRemaining: 8,
				}],
			}));
			cy.getCy(`column-status-${task.id}`).should('have.text', DownloadStatus.Downloading);
			cy.contains('.q-notification', 'Could not confirm the change').should('not.exist');
		});
	});

	it('Should link a sourced download title to its exact library detail route', () => {
		cy.basePageSetup({
			seed: 47021,
			plexAccountCount: 1,
			plexServerCount: 1,
			plexMovieLibraryCount: 1,
			movieDownloadTask: 1,
			isLoggedIn: true,
		}).then((data) => {
			const task = data.serverDownloadProgress[0]!.downloads[0]!;
			const libraryId = data.plexLibraries.find((library) => library.type === PlexMediaType.Movie)!.id;
			const movie = generatePlexMedia({ config: data.config, partialData: { id: 84, type: PlexMediaType.Movie, plexLibraryId: libraryId, plexServerId: data.plexServers[0]!.id, title: 'Exact download source' } });
			task.status = DownloadStatus.Downloading;
			Object.assign(task, { plexLibraryId: libraryId, mediaId: movie.id });
			cy.intercept('GET', PlexMediaPaths.getMediaDetailByIdEndpoint(movie.id, { type: movie.type }), { body: generateResultDTO(movie) }).as('sourceMovie');
			cy.intercept({ method: 'GET', pathname: '/api/Download' }, {
				statusCode: 200,
				body: generateResultDTO({ downloads: data.serverDownloadProgress, patchSequenceByServer: {} }),
			});
			cy.visit(route('/downloads'));
			const path = `/movies/${libraryId}/details/${movie.id}`;
			cy.getCy(`column-title-${task.id}`).should('have.attr', 'href').and('include', path);
			cy.getCy(`column-title-${task.id}`).click();
			cy.wait('@sourceMovie');
			cy.location('pathname').should('include', path);
			cy.location('search').should('eq', '');
			cy.contains(movie.title).should('be.visible');
			cy.go('back');
			cy.location('pathname').should('match', /\/downloads\/?$/);
			cy.getCy(`column-title-${task.id}`).click();
			cy.wait('@sourceMovie');
			cy.get('button[aria-label="Back"]').filter(':visible').first().click();
			cy.location('pathname').should('match', /\/downloads\/?$/);
		});
	});

	it('Should render an unavailable source as plain text without notifying or navigating', () => {
		cy.basePageSetup({
			seed: 47022,
			plexAccountCount: 1,
			plexServerCount: 1,
			movieDownloadTask: 1,
			isLoggedIn: true,
		}).then((data) => {
			const task = data.serverDownloadProgress[0]!.downloads[0]!;
			cy.visit(route('/downloads'));
			cy.getCy(`column-title-${task.id}`).should('match', 'span').and('have.text', task.title).click();
			cy.location('pathname').should('match', /\/downloads\/?$/);
			cy.get('.q-notification').should('not.exist');
		});
	});
	it('Should open the containing show from a mobile episode download title', () => {
		cy.viewport(390, 844);
		cy.basePageSetup({
			seed: 47023,
			plexAccountCount: 1,
			plexServerCount: 1,
			plexTvShowLibraryCount: 1,
			tvShowDownloadTask: 1,
			seasonDownloadTask: 1,
			episodeDownloadTask: 1,
			isLoggedIn: true,
		}).then((data) => {
			const showTask = data.serverDownloadProgress[0]!.downloads.find((row) => row.mediaType === PlexMediaType.TvShow)!;
			const task = showTask.children[0]!.children[0]!;
			showTask.status = DownloadStatus.Downloading;
			task.status = DownloadStatus.Completed;
			const libraryId = data.plexLibraries.find((library) => library.type === PlexMediaType.TvShow)!.id;
			const show = generatePlexMedia({ config: data.config, partialData: { id: 84, type: PlexMediaType.TvShow, plexLibraryId: libraryId, plexServerId: data.plexServers[0]!.id, title: 'Original source show' } });
			Object.assign(task, { plexLibraryId: libraryId, mediaId: show.id, title: 'A long episode title that should wrap across the card' });
			cy.intercept('GET', PlexMediaPaths.getMediaDetailByIdEndpoint(show.id, { type: show.type }), { body: generateResultDTO(show) }).as('sourceShow');
			cy.intercept({ method: 'GET', pathname: '/api/Download' }, {
				statusCode: 200,
				body: generateResultDTO({ downloads: data.serverDownloadProgress, patchSequenceByServer: {} }),
			});
			cy.visit(route('/downloads'));
			for (const row of [showTask, showTask.children[0]!, task]) {
				cy.getCy(`column-title-${row.id}`).should(($title) => {
					const card = $title.closest('article')[0]!;
					expect($title[0]!.getBoundingClientRect().width, 'title uses most of its card').to.be.greaterThan(card.clientWidth * 0.75);
				});
			}
			cy.getCy(`column-status-${showTask.id}`).should('have.text', DownloadStatus.Downloading);
			cy.getCy(`column-status-${task.id}`).should('have.text', DownloadStatus.Completed);
			cy.getCy(`column-title-${task.id}`).click();
			cy.wait('@sourceShow');
			cy.location('pathname').should('include', `/tvshows/${libraryId}/details/${show.id}`);
			cy.location('search').should('eq', '');
			cy.contains(show.title).should('be.visible');
		});
	});

	it('Should refresh downloads once and display the new status after a refresh notification', () => {
		cy.basePageSetup({
			seed: 47020,
			plexAccountCount: 1,
			plexServerCount: 1,
			plexMovieLibraryCount: 1,
			movieDownloadTask: 1,
			isLoggedIn: true,
		}).then((data) => {
			const initialTask = data.serverDownloadProgress[0]!.downloads[0]!;
			const refreshedDownloads = cloneDeep(data.serverDownloadProgress);
			const refreshedStatus = initialTask.status === DownloadStatus.Completed ? DownloadStatus.Paused : DownloadStatus.Completed;
			refreshedDownloads[0]!.downloads[0]!.status = refreshedStatus;
			cy.visit(route('/downloads'));
			getVisibleCy(`column-status-${initialTask.id}`).should('have.text', initialTask.status);
			let refreshRequests = 0;
			cy.intercept({ method: 'GET', pathname: '/api/Download' }, (request) => {
				refreshRequests++;
				request.reply({ statusCode: 200, body: generateResultDTO({ downloads: refreshedDownloads, patchSequenceByServer: {} }) });
			}).as('refreshDownloads');

			cy.hubPublish('notifications', MessageTypes.RefreshNotification, RefreshDataType.DownloadTasks);
			cy.wait('@refreshDownloads');
			getVisibleCy(`column-status-${initialTask.id}`).should('have.text', refreshedStatus);
			cy.then(() => expect(refreshRequests).to.equal(1));
		});
	});

	it('Should offer distinct Start and Restart controls for a storage error', () => {
		cy.basePageSetup({
			seed: 47022, plexAccountCount: 1, plexServerCount: 1, plexMovieLibraryCount: 1, movieDownloadTask: 1, isLoggedIn: true,
		}).then((data) => {
			const queue = cloneDeep(data.serverDownloadProgress);
			const task = queue[0]!.downloads[0]!;
			task.status = DownloadStatus.StorageError;
			task.percentage = 50;
			task.dataReceived = task.dataTotal / 2;
			cy.intercept('GET', DownloadPaths.getAllDownloadTasksEndpoint(), (request) => {
				request.reply({ statusCode: 200, body: generateResultDTO({ downloads: queue, patchSequenceByServer: {} }) });
			}).as('storageErrorQueue');
			const startPath = DownloadPaths.startDownloadTaskEndpoint(task.id);
			cy.intercept('PUT', startPath, (request) => {
				task.status = DownloadStatus.Downloading;
				request.reply({ statusCode: 200, body: generateResultDTO(null) });
			}).as('resumeDownload');
			cy.intercept('PUT', DownloadPaths.restartDownloadTaskEndpoint(task.id), (request) => {
				task.status = DownloadStatus.Queued;
				task.dataReceived = 0;
				task.percentage = 0;
				request.reply({ statusCode: 200, body: generateResultDTO(null) });
			}).as('restartDownload');

			cy.visit(route('/downloads'));
			cy.wait('@storageErrorQueue');
			getVisibleCy(`column-status-${task.id}`).should('have.text', 'Storage Error');
			getVisibleCy(`column-percentage-${task.id}`).should('have.text', '50%');
			getVisibleCy(`column-actions-restart-${task.id}`).should('have.attr', 'aria-label', `Restart: ${task.title}`);
			getVisibleCy(`column-actions-start-${task.id}`).should('have.attr', 'aria-label', `Start: ${task.title}`).click();
			cy.wait('@resumeDownload').its('response.statusCode').should('equal', 200);

			cy.hubPublish('notifications', MessageTypes.RefreshNotification, RefreshDataType.DownloadTasks);
			cy.wait('@storageErrorQueue');
			getVisibleCy(`column-status-${task.id}`).should('have.text', DownloadStatus.Downloading);
			getVisibleCy(`column-percentage-${task.id}`).should('have.text', '50%');

			cy.then(() => {
				task.status = DownloadStatus.StorageError;
			});
			cy.hubPublish('notifications', MessageTypes.RefreshNotification, RefreshDataType.DownloadTasks);
			cy.wait('@storageErrorQueue');
			getVisibleCy(`column-actions-restart-${task.id}`).click();
			cy.wait('@restartDownload').its('response.statusCode').should('equal', 200);
			cy.hubPublish('notifications', MessageTypes.RefreshNotification, RefreshDataType.DownloadTasks);
			cy.wait('@storageErrorQueue');
			getVisibleCy(`column-status-${task.id}`).should('have.text', DownloadStatus.Queued);
		});
	});

	it('Should remove an empty TV download branch when its last file is deleted remotely', () => {
		cy.basePageSetup({
			seed: 47023, plexAccountCount: 1, plexServerCount: 1, tvShowDownloadTask: 2, movieDownloadTask: 0,
			seasonDownloadTask: 1, episodeDownloadTask: 1, isLoggedIn: true,
		}).then((data) => {
			const server = cloneDeep(data.serverDownloadProgress[0]!);
			const [show, retained] = server.downloads;
			const season = show!.children[0]!;
			const episode = season.children[0]!;
			const file = { ...episode, id: `${episode.id}-file`, title: `${episode.title}.mkv` };
			episode.children = [file];
			cy.intercept('GET', DownloadPaths.getAllDownloadTasksEndpoint(), (request) => {
				request.reply({ statusCode: 200, body: generateResultDTO({ downloads: [server], patchSequenceByServer: {} }) });
			}).as('nestedQueue');
			cy.visit(route('/downloads'));
			cy.wait('@nestedQueue');
			getVisibleCy(`column-title-${show!.id}`).should('have.text', show!.title);
			getVisibleCy(`column-title-${retained!.id}`).should('have.text', retained!.title);

			cy.then(() => {
				server.downloads = [retained!];
			});
			cy.hubPublish('download', MessageTypes.DownloadPatch, toDownloadPatchMessagePackTuple({
				serverId: server.id, sequence: 1, deletedIds: [file.id], upserts: [],
			}));
			cy.getCy(`column-title-${show!.id}`).should('not.exist');
			getVisibleCy(`column-title-${retained!.id}`).should('have.text', retained!.title);
			cy.reload();
			cy.wait('@nestedQueue');
			cy.getCy(`column-title-${show!.id}`).should('not.exist');
			getVisibleCy(`column-title-${retained!.id}`).should('have.text', retained!.title);
		});
	});

	it('Should keep snapshot status and controls ahead of late patches while accepting newer patches', () => {
		cy.basePageSetup({
			seed: 47021,
			plexAccountCount: 1,
			plexServerCount: 1,
			plexMovieLibraryCount: 1,
			movieDownloadTask: 1,
			isLoggedIn: true,
		}).then((data) => {
			const initialDownloads = cloneDeep(data.serverDownloadProgress);
			const initialTask = initialDownloads[0]!.downloads[0]!;
			initialTask.status = DownloadStatus.Queued;
			const completedDownloads = cloneDeep(initialDownloads);
			const completedTask = completedDownloads[0]!.downloads[0]!;
			completedTask.status = DownloadStatus.Completed;
			completedTask.percentage = 100;
			completedTask.dataReceived = completedTask.dataTotal;
			const held = Promise.withResolvers<null>();
			let requests = 0;
			cy.intercept({ method: 'GET', pathname: '/api/Download' }, (request) => {
				if (++requests === 2) {
					return held.promise.then(() => request.reply({
						statusCode: 200,
						body: generateResultDTO({
							downloads: completedDownloads,
							patchSequenceByServer: { [completedDownloads[0]!.id]: 10 },
						}),
					}));
				}
				request.reply({
					statusCode: 200,
					body: generateResultDTO({ downloads: initialDownloads, patchSequenceByServer: {} }),
				});
			}).as('snapshot');

			cy.visit(route('/downloads'));
			cy.wait('@snapshot');
			getVisibleCy(`column-status-${initialTask.id}`).should('have.text', DownloadStatus.Queued);
			cy.hubPublish('notifications', MessageTypes.RefreshNotification, RefreshDataType.DownloadTasks);
			cy.wrap(null).should(() => expect(requests).to.equal(2));

			const publishPatch = (sequence: number, status: DownloadStatus) => cy.hubPublish('download', MessageTypes.DownloadPatch, toDownloadPatchMessagePackTuple({
				serverId: completedDownloads[0]!.id,
				sequence,
				deletedIds: [],
				upserts: [{
					id: initialTask.id, parentId: '', status, percentage: status === DownloadStatus.Completed ? 100 : 50,
					dataReceived: status === DownloadStatus.Completed ? completedTask.dataTotal : completedTask.dataTotal / 2,
					dataTotal: completedTask.dataTotal, downloadSpeed: status === DownloadStatus.Downloading ? 1024 : 0, timeRemaining: 0,
				}],
			}));

			publishPatch(10, DownloadStatus.Downloading);
			cy.then(() => held.resolve(null));
			cy.wait('@snapshot');
			getVisibleCy(`column-status-${initialTask.id}`).should('have.text', DownloadStatus.Completed);
			getVisibleCy(`column-actions-clear-${initialTask.id}`).should('exist');
			getVisibleCy(`column-actions-restart-${initialTask.id}`).should('exist');

			publishPatch(10, DownloadStatus.Paused);
			getVisibleCy(`column-status-${initialTask.id}`).should('have.text', DownloadStatus.Completed);
			getVisibleCy(`column-actions-clear-${initialTask.id}`).should('exist');
			getVisibleCy(`column-actions-restart-${initialTask.id}`).should('exist');

			publishPatch(11, DownloadStatus.Downloading);
			getVisibleCy(`column-status-${initialTask.id}`).should('have.text', DownloadStatus.Downloading);
			getVisibleCy(`column-actions-pause-${initialTask.id}`).should('exist');
			getVisibleCy(`column-actions-stop-${initialTask.id}`).should('exist');
		});
	});

	it('Should keep the whole queue visible and live while collapsed on desktop and mobile', () => {
		cy.viewport(1280, 800);
		cy.basePageSetup({
			seed: 774, plexAccountCount: 1, plexServerCount: 1, plexMovieLibraryCount: 1, movieDownloadTask: 3, tvShowDownloadTask: 0,
		}).then((data) => {
			const server = cloneDeep(data.serverDownloadProgress[0]!);
			const [active, waiting, done] = server.downloads;
			Object.assign(active!, {
				status: DownloadStatus.Downloading, dataReceived: 20e9, dataTotal: 22e9, downloadSpeed: 10e6, timeRemaining: 200,
			});
			waiting!.dataTotal = 58e9;
			Object.assign(done!, { status: DownloadStatus.Completed, dataTotal: 20e9 });
			cy.intercept('GET', DownloadPaths.getAllDownloadTasksEndpoint(), {
				body: generateResultDTO({ downloads: [server], patchSequenceByServer: {} }),
			});
			cy.visit(route('/downloads'));
			const summary = () => cy.getCy(`server-queue-summary-${server.id}`).should('be.visible');
			summary().should(($summary) => {
				const header = $summary.closest('.download-server-header')[0]!;
				const bounds = header.getBoundingClientRect();
				const name = header.querySelector('.download-server-header__name')!.getBoundingClientRect();
				const progress = $summary[0]!.getBoundingClientRect();
				expect(progress.left).to.be.closeTo(bounds.left, 1);
				expect(progress.right).to.be.at.most(name.left);
				expect(name.left + name.width / 2).to.be.closeTo(bounds.left + bounds.width / 2, 1);
			});
			cy.getCy(`tree-select-${active!.id}`).click();
			cy.getCy('toggle-download-table-button').click();
			summary().should('contain.text', '40 GB / 100 GB').and('contain.text', 'ETA ~1h 40m');
			cy.hubPublish('download', MessageTypes.DownloadPatch, toDownloadPatchMessagePackTuple({
				serverId: server.id, sequence: 1, deletedIds: [done!.id], upserts: [],
			}));
			summary().should('contain.text', '20 GB / 80 GB').and('contain.text', 'ETA ~1h 40m');
			cy.viewport(375, 750);
			cy.hubPublish('download', MessageTypes.DownloadPatch, toDownloadPatchMessagePackTuple({
				serverId: server.id, sequence: 2, deletedIds: [],
				upserts: [{ ...active!, parentId: '', status: DownloadStatus.Paused, dataReceived: 21e9, downloadSpeed: 0 }],
			}));
			summary().should('contain.text', '21 GB / 80 GB downloaded').and('contain.text', 'ETA ~1h 38m if resumed')
				.should(($summary) => {
					const bounds = $summary[0]!.getBoundingClientRect();
					expect(bounds.left).to.be.at.least(0);
					expect(bounds.right).to.be.at.most(375);
				});
			cy.getCy('download-mobile-list').should('not.be.visible');
		});
	});
	it('Should update the download task row when the download process is updated', () => {
		cy.basePageSetup({
			plexAccountCount: 1,
			plexServerCount: 1,
			plexMovieLibraryCount: 5,
			movieDownloadTask: 3,
		});

		cy.visit(route('/downloads'));
		cy.url().should('eq', route('/downloads'));

		cy.getPageData().then((data) => {
			const downloadTasks = data.serverDownloadProgress[0]!.downloads;
			Cypress._.times(downloadTasks.length, (downloadTaskIndex) => {
				const iterations = 10;
				Cypress._.times(iterations + 1, (i) => {
					const updatedProgress = cloneDeep(data.serverDownloadProgress[0]!);
					const downloadTask = updatedProgress.downloads[downloadTaskIndex];
					if (!downloadTask) {
						return;
					}
					const dataReceived = i * (downloadTask.dataTotal / iterations);
					const percentage = i * 10;
					const status = percentage === 100
						? DownloadStatus.Completed
						: percentage === 0
							? DownloadStatus.Queued
							: DownloadStatus.Downloading;
					const downloadSpeed = status === DownloadStatus.Queued ? 0 : downloadTask.dataTotal / iterations;
					const timeRemaining = status === DownloadStatus.Queued ? 0 : iterations - i;
					updatedProgress.downloads = [
						{
							...downloadTask,
							percentage,
							status,
							timeRemaining,
							dataReceived,
							downloadSpeed,
						},
					];
					cy.hubPublish('download', MessageTypes.ServerDownloadProgress, updatedProgress);
					getVisibleCy(`column-status-${downloadTask.id}`).should('have.text', status);
					getVisibleCy(`column-dataReceived-${downloadTask.id}`).should('have.text', dataReceived === 0 ? '-' : prettyBytes(dataReceived));
					getVisibleCy(`column-dataTotal-${downloadTask.id}`).should('have.text', prettyBytes(downloadTask.dataTotal));
					getVisibleCy(`column-downloadSpeed-${downloadTask.id}`).should(
						'have.text',
						status === DownloadStatus.Queued ? '-' : prettyBytes(downloadSpeed) + `/s`,
					);
					getVisibleCy(`column-percentage-${downloadTask.id}`).should('have.text', `${percentage}%`);
					getVisibleCy(`column-actions-details-${downloadTask.id}`).should('exist');

					if (status == DownloadStatus.Downloading) {
						getVisibleCy(`column-actions-pause-${downloadTask.id}`).should('exist');
						getVisibleCy(`column-actions-stop-${downloadTask.id}`).should('exist');
					}

					if (status == DownloadStatus.Completed) {
						getVisibleCy(`column-actions-clear-${downloadTask.id}`).should('exist');
						getVisibleCy(`column-actions-restart-${downloadTask.id}`).should('exist');
					}
					// Format timeRemaining as MM:SS
					const minutes = Math.floor(timeRemaining / 60).toString().padStart(2, '0');
					const seconds = (timeRemaining % 60).toString().padStart(2, '0');
					const formattedTimeRemaining = status === DownloadStatus.Queued
						? '-'
						: timeRemaining > 0
							? `${minutes}:${seconds}`
							: '-';

					getVisibleCy(`column-timeRemaining-${downloadTask.id}`).should(
						'have.text',
						formattedTimeRemaining,
					);
				});
			});
		});
	});

	it('Should open details dialog when clicking on the details action button next to a download task row', () => {
		cy.basePageSetup({
			plexAccountCount: 1,
			plexServerCount: 1,
			plexMovieLibraryCount: 5,
			movieDownloadTask: 5,
			setDownloadDetails: true,
		});
		cy.visit(route('/downloads'));
		cy.url().should('eq', route('/downloads'));
		cy.getPageData().then((data) => {
			const downloadTask = data.detailDownloadTasks[0]!;
			cy.intercept({
				method: 'GET',
				pathname: `/api/Download/logs/${downloadTask.id}`,
			}, generateResultDTO([])).as('downloadTaskLogs');
			getVisibleCy(`column-actions-details-${downloadTask.id}`).click();
			cy.wait('@downloadTaskLogs');
			cy.getCy('download-details-dialog-status').should('contain.text', downloadTask.status);
			cy.getCy('download-details-dialog-file-name').should('contain.text', downloadTask.fileName);
			cy.getCy('download-details-dialog-download-path').should('contain.text', downloadTask.downloadDirectory);
			cy.getCy('download-details-dialog-destination-path').should('contain.text', downloadTask.destinationDirectory);
			cy.getCy('download-details-dialog-download-url').should('contain.text', downloadTask.downloadUrl);
		});
	});
	it('Should remove completed rows cleared elsewhere while retaining active rows after notification', () => {
		cy.basePageSetup({
			seed: 47095, plexAccountCount: 1, plexServerCount: 1, plexMovieLibraryCount: 1, movieDownloadTask: 2,
		}).then((data) => {
			const queue = cloneDeep(data.serverDownloadProgress);
			const removed = queue[0]!.downloads[0]!;
			const active = queue[0]!.downloads[1]!;
			removed.status = DownloadStatus.Completed;
			active.status = DownloadStatus.Queued;
			cy.intercept({ method: 'GET', pathname: '/api/Download' }, (request) => {
				request.reply({ statusCode: 200, body: generateResultDTO({ downloads: queue, patchSequenceByServer: {} }) });
			}).as('recipientQueue');
			cy.visit(route('/downloads'));
			cy.getCy(`column-status-${removed.id}`).first().scrollIntoView().should('have.text', DownloadStatus.Completed);
			cy.getCy(`column-status-${active.id}`).first().scrollIntoView().should('have.text', DownloadStatus.Queued);

			// Another client completes the clear; this browser receives only its notification.
			cy.then(() => {
				queue[0]!.downloads = [active];
			});
			cy.hubPublish('notifications', MessageTypes.RefreshNotification, RefreshDataType.DownloadTasks);
			cy.wait('@recipientQueue');
			cy.getCy(`column-title-${removed.id}`).should('not.exist');
			cy.getCy(`column-status-${active.id}`).first().scrollIntoView().should('have.text', DownloadStatus.Queued);
			cy.reload();
			cy.wait('@recipientQueue');
			cy.getCy(`column-title-${removed.id}`).should('not.exist');
			cy.getCy(`column-status-${active.id}`).first().scrollIntoView().should('have.text', DownloadStatus.Queued);
		});
	});
	it('Should stop and delete only checked downloads from the clicked table when two servers have selections', () => {
		cy.viewport(1280, 800);
		cy.basePageSetup({
			seed: 47594, plexAccountCount: 1, plexServerCount: 2, movieDownloadTask: 4, tvShowDownloadTask: 0, isLoggedIn: true,
		}).then((data) => {
			const server = cloneDeep(data.serverDownloadProgress[0]!);
			const [parent, active, retained, completed] = server.downloads;
			active!.status = DownloadStatus.Downloading;
			retained!.status = DownloadStatus.Paused;
			completed!.status = DownloadStatus.Completed;
			parent!.children = [active!, retained!];
			server.downloads = [parent!, completed!];
			const otherTask = { ...completed!, id: 'a0fdd12e-8ec2-4c64-b348-b7174aeeeb22', title: 'Other server movie' };
			const otherServer = {
				id: data.plexServers.find((item) => item.id !== server.id)!.id,
				downloadableTasksCount: 1,
				downloads: [otherTask],
			};
			cy.intercept('GET', DownloadPaths.getAllDownloadTasksEndpoint(), (request) => {
				request.reply({ body: generateResultDTO({ downloads: [server, otherServer], patchSequenceByServer: {} }) });
			}).as('bulkQueue');
			let attempts = 0;
			cy.intercept('DELETE', DownloadPaths.deleteDownloadTaskEndpoint(), (request) => {
				if (++attempts === 3) {
					expect(request.body).to.deep.equal([otherTask.id]);
					otherServer.downloads = [];
					request.reply({ body: generateResultDTO(null) });
					return;
				}
				expect(request.body).to.deep.equal([active!.id, completed!.id]);
				if (attempts === 1) {
					request.reply({ statusCode: 503, body: generateFailedResultDTO({ statusCode: 503, errors: [] }) });
					return;
				}
				parent!.children = [retained!];
				server.downloads = [parent!];
				request.reply({ body: generateResultDTO(null) });
			}).as('bulkDelete');

			cy.visit(route('/downloads'));
			cy.wait('@bulkQueue');
			cy.getCy('delete-selected-downloads').should('not.exist');
			cy.getCy(`tree-select-${parent!.id}`).click();
			const getTopLeftAction = () => cy.getCy(`tree-select-${parent!.id}`).closest('.downloads-table')
				.find('[data-cy="delete-selected-downloads"]').should('be.visible').should(($button) => {
					const header = $button.closest('.download-server-header')[0]!.getBoundingClientRect();
					const button = $button[0]!.getBoundingClientRect();
					expect(button.left).to.be.closeTo(header.left, 1);
					expect(button.top).to.be.closeTo(header.top, 5);
					expect(button.right).to.be.at.most(header.right + 1);
				});
			getTopLeftAction();
			cy.getCy(`tree-select-${parent!.id}`).click();
			cy.getCy('delete-selected-downloads').should('not.exist');
			cy.getCy(`tree-select-${parent!.id}`).click();
			cy.getCy(`column-title-${parent!.id}`).closest('tr').find('button[data-pc-group-section="rowactionbutton"]').click();
			cy.getCy(`tree-select-${retained!.id}`).click();
			cy.getCy(`tree-select-${completed!.id}`).click();
			cy.getCy(`tree-select-${parent!.id}`).should('have.attr', 'aria-checked', 'mixed');
			cy.getCy(`tree-select-${otherTask.id}`).click();
			cy.getCy('delete-selected-downloads').should('have.length', 2);
			getTopLeftAction().click();
			cy.getCy('confirmation-dialog').should('contain.text', 'Delete 2 download tasks?');
			cy.getCy('confirmation-dialog-cancel-button').click();
			cy.getCy('confirmation-dialog').should('not.exist');
			cy.get('@bulkDelete.all').should('have.length', 0);

			cy.viewport(390, 844);
			cy.getCy('download-mobile-list').should('be.visible');
			cy.getCy(`tree-select-${retained!.id}`).should('have.attr', 'aria-checked', 'false');
			getTopLeftAction().click();
			cy.getCy('confirmation-dialog-confirmation-button').click();
			cy.wait('@bulkDelete').its('response.statusCode').should('eq', 503);
			cy.getCy('confirmation-dialog').should('be.visible').and('contain.text', 'Delete 2 download tasks?');
			cy.getCy('confirmation-dialog-confirmation-button').should('not.be.disabled').click();
			cy.wait('@bulkDelete').its('response.statusCode').should('eq', 200);
			cy.wait('@bulkQueue');
			cy.getCy('confirmation-dialog').should('not.exist');
			cy.getCy('delete-selected-downloads').should('have.length', 1);
			cy.getCy(`column-title-${active!.id}`).should('not.exist');
			cy.getCy(`column-title-${completed!.id}`).should('not.exist');
			cy.getCy(`column-title-${retained!.id}`).should('be.visible');
			cy.getCy(`tree-select-${otherTask.id}`).should('have.attr', 'aria-checked', 'true');
			cy.getCy('delete-selected-downloads').click();
			cy.getCy('confirmation-dialog').should('contain.text', 'Delete 1 download task?');
			cy.getCy('confirmation-dialog-confirmation-button').click();
			cy.wait('@bulkDelete').its('response.statusCode').should('eq', 200);
			cy.wait('@bulkQueue');
			cy.getCy(`column-title-${otherTask.id}`).should('not.exist');
			cy.getCy(`column-title-${retained!.id}`).should('exist');
			cy.getCy('delete-selected-downloads').should('not.exist');
			cy.get('@bulkDelete.all').should('have.length', 3);
		});
	});

	it('Should retain failed clear and delete actions and recover through retry and reload', () => {
		cy.viewport(1280, 800);
		cy.basePageSetup({
			seed: 47094, plexAccountCount: 1, plexServerCount: 1, plexMovieLibraryCount: 1, movieDownloadTask: 2,
		}).then((data) => {
			data.settings.debugSettings.maskServerNames = true;
			data.settings.debugSettings.aliasServerNames = true;
			const serverName = data.plexServers[0]!.name;
			const queue = cloneDeep(data.serverDownloadProgress);
			const completed = queue[0]!.downloads[0]!;
			const retained = queue[0]!.downloads[1]!;
			const setStatus = (item: DownloadProgressDTO, status: DownloadStatus) => {
				item.status = status;
				for (const child of item.children ?? []) setStatus(child, status);
			};
			setStatus(completed, DownloadStatus.Completed);
			setStatus(retained, DownloadStatus.Stopped);
			cy.intercept({ method: 'GET', pathname: '/api/Download' }, (request) => {
				request.reply({ statusCode: 200, body: generateResultDTO({ downloads: queue, patchSequenceByServer: {} }) });
			}).as('queue');
			const failure = generateFailedResultDTO({
				statusCode: 503, errors: [{ message: 'Download mutation unavailable', reasons: [], metadata: {} }],
			});
			let clearAttempts = 0;
			cy.intercept('DELETE', `**/api/Download/clear/${queue[0]!.id}`, (request) => {
				if (++clearAttempts === 1) {
					request.reply({ statusCode: 503, body: failure });
					return;
				}
				queue[0]!.downloads = [retained];
				request.reply({ statusCode: 200, body: generateResultDTO({ count: 1 }) });
			}).as('clear');
			let deleteAttempts = 0;
			cy.intercept('DELETE', '**/api/Download/delete', (request) => {
				expect(request.body).to.deep.equal([retained.id]);
				if (++deleteAttempts === 1) {
					request.reply({ statusCode: 503, body: failure });
					return;
				}
				queue[0]!.downloads = [];
				request.reply({ statusCode: 200, body: generateResultDTO(null) });
			}).as('delete');

			cy.visit(route('/downloads'));
			getVisibleCy(`column-status-${completed.id}`).should('have.text', DownloadStatus.Completed);
			cy.getCy('clear-completed-by-server-button').first().scrollIntoView().should('be.visible').click();
			cy.getCy('confirmation-dialog-confirmation-button').click();
			cy.wait('@clear').its('response.statusCode').should('equal', 503);
			cy.get('.download-server-header__title .title').invoke('text').then((text) => {
				const alias = text.trim();
				expect(alias).not.to.be.oneOf(['', '**MASKED**', serverName]);
				cy.contains('.q-notification', `Could not confirm that completed downloads were cleared on ${alias}.`)
					.should('be.visible').and('not.contain.text', serverName);
			});
			cy.getCy('alert-dialog').should('not.exist');
			cy.getCy('confirmation-dialog').should('be.visible');
			cy.getCy(`column-title-${completed.id}`).should('exist');
			cy.getCy('confirmation-dialog-confirmation-button').should('not.be.disabled').click();
			cy.wait('@clear').its('response.statusCode').should('equal', 200);
			cy.getCy('confirmation-dialog').should('not.exist');
			cy.getCy(`column-title-${completed.id}`).should('not.exist');
			cy.getCy(`column-title-${retained.id}`).first().scrollIntoView().should('be.visible').and('have.text', retained.title);

			cy.getCy(`column-actions-delete-${retained.id}`).first().scrollIntoView().should('be.visible').click();
			cy.wait('@delete').its('response.statusCode').should('equal', 503);
			cy.contains('.q-notification', `Could not confirm the change to “${retained.title}”`).should('be.visible');
			cy.getCy('alert-dialog').should('not.exist');
			cy.getCy(`column-title-${retained.id}`).first().scrollIntoView().should('be.visible').and('have.text', retained.title);
			cy.getCy(`column-actions-delete-${retained.id}`).first().scrollIntoView().should('not.be.disabled').click();
			cy.wait('@delete').its('response.statusCode').should('equal', 200);
			cy.getCy(`column-title-${retained.id}`).should('not.exist');
			cy.reload();
			cy.wait('@queue');
			cy.getCy(`column-title-${completed.id}`).should('not.exist');
			cy.getCy(`column-title-${retained.id}`).should('not.exist');
		});
	});
	it('Should recover missed queue changes without overwriting a reconnect patch and still clear completed rows', () => {
		cy.basePageSetup({
			seed: 47098, plexAccountCount: 1, plexServerCount: 1, plexMovieLibraryCount: 1, movieDownloadTask: 2,
		}).then((data) => {
			const queue = cloneDeep(data.serverDownloadProgress);
			const current = queue[0]!.downloads[0]!;
			const removed = queue[0]!.downloads[1]!;
			for (const task of queue[0]!.downloads) {
				task.children = [];
				task.status = DownloadStatus.Stopped;
			}
			const held = Promise.withResolvers<null>();
			let requests = 0;
			cy.intercept({ method: 'GET', pathname: '/api/Download' }, (request) => {
				const response = generateResultDTO({ downloads: cloneDeep(queue), patchSequenceByServer: {} });
				if (++requests === 2) return held.promise.then(() => request.reply({ statusCode: 200, body: response }));
				request.reply({ statusCode: 200, body: response });
			}).as('recoveryQueue');
			cy.visit(route('/downloads'), { onBeforeLoad: installReconnectFixture });
			cy.wait('@recoveryQueue');
			cy.getCy(`column-status-${current.id}`).first().should('have.text', DownloadStatus.Stopped);
			const patch = {
				serverId: queue[0]!.id, sequence: 99, deletedIds: [], upserts: [{
					id: current.id, parentId: '', status: DownloadStatus.Downloading, percentage: 75,
					dataReceived: 75, dataTotal: 100, downloadSpeed: 0, timeRemaining: 0,
				}],
			};
			cy.hubPublish('download', MessageTypes.DownloadPatch, toDownloadPatchMessagePackTuple(patch));
			cy.getCy(`column-status-${current.id}`).first().should('have.text', DownloadStatus.Downloading);
			cy.then(() => {
				queue[0]!.downloads = [current];
				current.status = DownloadStatus.Paused;
			});
			cy.hubPublish('download', 'FixtureReconnect', null);
			cy.wrap(null).should(() => expect(requests).to.equal(2));
			cy.then(() => {
				patch.sequence = 1;
				patch.upserts[0]!.status = DownloadStatus.Completed;
				return cy.hubPublish('download', MessageTypes.DownloadPatch, toDownloadPatchMessagePackTuple(patch));
			});
			cy.getCy(`column-status-${current.id}`).first().should('have.text', DownloadStatus.Completed);
			cy.then(() => held.resolve(null));
			cy.wait('@recoveryQueue');
			cy.getCy(`column-title-${removed.id}`).should('not.exist');
			cy.getCy(`column-status-${current.id}`).first().should('have.text', DownloadStatus.Completed);
			cy.intercept('DELETE', `**/api/Download/clear/${queue[0]!.id}`, (request) => {
				queue[0]!.downloads = [];
				request.reply({ statusCode: 200, body: generateResultDTO({ count: 1 }) });
			}).as('clearRecoveredQueue');
			cy.getCy('clear-completed-by-server-button').first().scrollIntoView().click();
			cy.getCy('confirmation-dialog-confirmation-button').click();
			cy.wait('@clearRecoveredQueue');
			cy.hubPublish('notifications', MessageTypes.RefreshNotification, RefreshDataType.DownloadTasks);
			cy.getCy('confirmation-dialog').should('not.exist');
			cy.getCy(`column-title-${current.id}`).should('not.exist');
			cy.reload();
			cy.wait('@recoveryQueue');
			cy.getCy(`column-title-${current.id}`).should('not.exist');
		});
	});
});
