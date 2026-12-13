import { route } from '@fixtures';
import { JobStatus, JobTypes, LibrarySyncJobStatus } from '@dto';
import { BackgroundJobsPaths } from '@api/generated/BackgroundJobs';
import { PlexLibraryPaths } from '@api-urls';
import { generateFailedResultDTO, generateJobStatusUpdate, generateLibrarySyncJobQueue, generateResultDTO } from '@mock';

describe('Check BackgroundActivityToggleButton', () => {
	beforeEach(() => {
		cy.basePageSetup({
			plexAccountCount: 1,
			plexServerCount: 3,
			maxServerConnections: 3,
		});
		cy.visit(route('/empty'));
	});

	it('restores a running connection check after reload and clears it when the backend reports none', () => {
		cy.getPageData();
		cy.getCy('background-activity-button-badge').should('not.exist');
		const path = BackgroundJobsPaths.getAllBackgroundJobsEndpoint();
		const job = generateJobStatusUpdate({
			jobType: JobTypes.CheckAllConnectionsStatusByPlexServerJob, jobStatus: JobStatus.Started, data: {},
		});
		cy.intercept('GET', path, { body: generateResultDTO([job]) }).as('runningJobs');
		cy.reload();
		cy.wait('@runningJobs');
		cy.getCy('background-activity-button-badge').should('contain.text', 1);
		cy.getCy('background-activity-button-loading').should('exist');
		cy.getCy('background-activity-button').click();
		cy.getCy(JobTypes.CheckAllConnectionsStatusByPlexServerJob + 'activity-button').should('be.visible');
		cy.intercept('GET', path, { body: generateResultDTO([]) }).as('noJobs');
		cy.reload();
		cy.wait('@noJobs');
		cy.getCy('background-activity-button').should('be.visible');
		cy.getCy('background-activity-button-loading').should('not.exist');
		cy.getCy('background-activity-button').click();
		cy.getCy('no-background-activity-button').should('be.visible');
	});

	it('warns when activity cannot be loaded and retries without reloading the page', () => {
		cy.getPageData();
		const path = BackgroundJobsPaths.getAllBackgroundJobsEndpoint();
		cy.intercept('GET', path, { statusCode: 500, body: generateFailedResultDTO() }).as('failedJobs');
		cy.reload();
		cy.wait('@failedJobs');
		cy.getCy('background-activity-sync-warning').should('be.visible');
		cy.getCy('background-activity-button').click();
		cy.getCy('no-background-activity-button').should('not.exist');
		cy.intercept('GET', path, { body: generateResultDTO([]) }).as('retryJobs');
		cy.getCy('background-activity-retry').should('contain.text', 'Retry').click();
		cy.wait('@retryJobs');
		cy.getCy('background-activity-sync-warning').should('not.exist');
		cy.getCy('background-activity-button').click();
		cy.getCy('no-background-activity-button').should('be.visible');
	});

	it('Should show loading while CheckPlexServerConnectionsJob runs and clear it on completion', function () {
		cy.getPageData().then((data) => {
			cy.getCy('background-activity-button').should('exist').and('be.visible');
			cy.getCy('background-activity-button-badge').should('not.exist');
			cy.getCy('background-activity-button-loading').should('not.exist');

			cy.hubPublishCheckPlexServerConnectionsJob(JobStatus.Started, data.plexServers, data.plexServerConnections);
			cy.getCy('background-activity-button').click();

			cy.getCy('background-activity-button-badge').should('contain.text', 1);
			cy.getCy('background-activity-button-loading').should('be.exist');

			cy.getCy(JobTypes.CheckAllConnectionsStatusByPlexServerJob + 'activity-button').click();

			cy.getCy('check-server-connection-dialog').should('exist').and('be.visible');

			cy.hubPublishCheckPlexServerConnectionsJob(JobStatus.Completed, data.plexServers, data.plexServerConnections);
			cy.getCy('background-activity-button-badge').should('not.exist');
			cy.getCy('background-activity-button-loading').should('not.exist');
		});
	});

	it('Should keep queue-only library sync activity visible from persisted queue rows', function () {
		cy.getPageData().then((data) => {
			const library = data.plexLibraries[0];
			if (!library) {
				throw new Error('Library not found');
			}

			cy.intercept('GET', PlexLibraryPaths.getLibrarySyncStatusEndpoint(), {
				statusCode: 200,
				body: generateResultDTO([generateLibrarySyncJobQueue({
					plexLibraryId: library.id,
					plexServerId: library.plexServerId,
					status: LibrarySyncJobStatus.Queued,
				})]),
			}).as('queuedSyncSnapshot');
			cy.reload();
			cy.wait('@queuedSyncSnapshot');
			cy.getCy('background-activity-button').click();
			cy.getCy('background-activity-button-badge').should('contain.text', 1);
			cy.getCy('background-activity-button-loading').should('exist');
			cy.getCy(JobTypes.LibrarySyncJob + 'activity-button').click();
			cy.getCy('sync-server-media-dialog').should('be.visible');
			cy.getCy('sync-server-media-dialog-library-status')
				.should('contain.text', 'Queued')
				.and('not.contain.text', '%');
			cy.getCy('sync-server-media-dialog-library-eta').should('not.exist');
		});
	});
});
