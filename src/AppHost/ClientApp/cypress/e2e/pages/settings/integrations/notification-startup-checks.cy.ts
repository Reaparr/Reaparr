import { IntegrationPaths } from '@api/generated/Integration';
import { headers, route } from '@fixtures';
import { IntegrationType, TestConnectionStatus, type IntegrationSummary } from '@dto';
import { generateResultDTO } from '@mock';

describe('Notification integration overview', () => {
	it('distinguishes a reachable receiver from one that rejects HEAD', () => {
		const testedAt = '2026-10-20T00:00:00.000Z';
		const items: IntegrationSummary[] = [
			{
				id: '00000000-0000-0000-0000-000000000011', name: 'Alerts', type: IntegrationType.Apprise,
				baseUrl: 'https://alerts.example.test', configured: true, enabled: true,
				startupCheck: { status: TestConnectionStatus.Success, httpStatusCode: 204, testedAt },
			},
			{
				id: '00000000-0000-0000-0000-000000000012', name: 'Receiver', type: IntegrationType.Webhook,
				baseUrl: 'https://receiver.example.test', configured: true, enabled: true,
				startupCheck: { status: TestConnectionStatus.Unknown, httpStatusCode: 405, testedAt },
			},
		];
		cy.basePageSetup({ plexAccountCount: 0, plexServerCount: 0 });
		cy.intercept('GET', IntegrationPaths.getIntegrationsEndpoint(), {
			statusCode: 200, body: generateResultDTO(items), ...headers,
		}).as('list');
		cy.visit(route('/settings/integrations'));
		cy.getPageData();
		cy.wait('@list');
		cy.getCy('integration-card').filter('[aria-label="Alerts"]').contains('Reachable at startup').should('be.visible');
		cy.getCy('integration-card').filter('[aria-label="Receiver"]').contains('HEAD not supported').should('be.visible');
	});
});
