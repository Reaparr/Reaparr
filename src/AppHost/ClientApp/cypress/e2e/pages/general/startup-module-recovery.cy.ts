import { route } from '@fixtures';
import french from '../../../../src/lang/fr-FR.json';

it('Retries a stale entry once and offers a refresh if the new page still cannot start', () => {
	cy.basePageSetup({ plexAccountCount: 0, plexServerCount: 1 });
	const url = route('/settings/advanced');
	cy.request<string>(url).then(({ body }) => {
		const html = new DOMParser().parseFromString(body, 'text/html');
		const entry = html.head.querySelector('script[type="module"][src]')!.getAttribute('src')!;
		const stale = '/_nuxt/obsolete.js';
		const headers = { 'content-type': 'text/html', 'cache-control': 'no-store' };
		// Simulate a cached document and module preload from the previous deployment.
		const stalePage = { headers, body: body.replaceAll(entry, stale) };
		cy.intercept({ method: 'GET', url, times: 1 }, stalePage);
		cy.intercept('GET', stale, { headers, body }).as('staleEntry');
		cy.visit(url);
		cy.wait('@staleEntry');
		cy.getCy('schedule-enable', { timeout: 10000 }).should('be.visible');
		cy.location('pathname').should('eq', '/settings/advanced');
		cy.getCy('page-load-message').should('not.exist');

		cy.intercept({ method: 'GET', url, times: 2 }, stalePage).as('stalePage');
		cy.setCookie('i18n_redirected', 'fr-FR', { domain: 'localhost' });
		cy.visit(url);
		cy.getCy('page-load-message').should('have.text', french['loading-messages'].failed);
		cy.get('@stalePage.all').should('have.length', 2);
		cy.getCy('page-load-refresh').should('be.visible').and('have.text', french.general.commands.refresh).click();
		cy.getCy('schedule-enable', { timeout: 10000 }).should('be.visible');
		cy.getCy('page-load-refresh').should('not.exist');
		cy.reload();
		cy.getCy('schedule-enable', { timeout: 10000 }).should('be.visible');
	});
});
