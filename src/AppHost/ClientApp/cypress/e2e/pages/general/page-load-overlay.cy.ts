import { AuthenticationPaths } from '@api-urls';
import { headers, route } from '@fixtures';
import { generateFailedResultDTO } from '@mock';
import english from '../../../../src/lang/en-US.json';
import french from '../../../../src/lang/fr-FR.json';

it('Keeps the original glowing splash visible until startup completes', () => {
	cy.viewport(320, 568);
	cy.basePageSetup({ isLoggedIn: false, plexAccountCount: 0, plexServerCount: 0 });
	const response = Promise.withResolvers<undefined>();
	cy.intercept('GET', AuthenticationPaths.authenticationStatusEndpoint(), (request) => response.promise.then(() => {
		request.reply({ statusCode: 401, body: generateFailedResultDTO({ statusCode: 401 }), ...headers });
	})).as('startup');

	cy.request<string>(route('/login')).then(({ body }) => {
		const html = new DOMParser().parseFromString(body, 'text/html');
		const message = html.querySelectorAll('[data-cy="page-load-message"]');
		expect(message).to.have.length(1);
		expect(message[0]?.textContent?.trim()).to.equal(english['loading-messages']['line-1']);
		expect(html.querySelector('#__nuxt-loader')?.textContent).to.include(french['loading-messages']['line-12']);
	});
	cy.setCookie('i18n_redirected', 'fr-FR', { domain: 'localhost' });
	cy.visit(route('/login'), {
		onBeforeLoad(win) {
			const lines = Object.keys(french['loading-messages']).filter((key) => key.startsWith('line-'));
			cy.stub(win.Math, 'random').returns((lines.indexOf('line-12') + 0.5) / lines.length);
			win.document.addEventListener('DOMContentLoaded', () => {
				cy.spy(win.document.querySelector('#__nuxt-loader')!, 'remove').as('removeSplash');
			}, { once: true });
		},
	});
	cy.get('@removeSplash').should('not.have.been.called');
	cy.getCy('page-load-refresh').should('not.be.visible');
	cy.getCy('page-load-message').should('be.visible').and('have.length', 1).should(($message) => {
		const line = $message[0]!;
		const logo = line.previousElementSibling!;
		expect(line.textContent?.trim()).to.equal(french['loading-messages']['line-12']);
		expect(line.lang).to.equal('fr-FR');
		expect(line.getBoundingClientRect().top).to.be.greaterThan(logo.getBoundingClientRect().bottom);
		const bounds = line.getBoundingClientRect();
		expect(bounds.left).to.be.greaterThan(0);
		expect(bounds.right).to.be.lessThan(320);
		const style = line.ownerDocument.defaultView!.getComputedStyle(line);
		expect(style.borderTopColor).to.equal('rgb(255, 0, 0)');
		expect(style.boxShadow).to.include('rgb(255, 0, 0)');
		expect(line.clientHeight - Number.parseFloat(style.paddingTop) - Number.parseFloat(style.paddingBottom))
			.to.be.closeTo(Number.parseFloat(style.lineHeight), 1);
	});
	cy.then(() => response.resolve(undefined));
	cy.wait('@startup');
	cy.get('@removeSplash').should('have.been.calledOnce');
	cy.getCy('page-load-message').should('not.exist');
	cy.getCy('login-submit-button').should('be.visible');
});
