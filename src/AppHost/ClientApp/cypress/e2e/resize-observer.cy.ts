import { route } from '@fixtures';

for (const path of ['/', '/downloads']) {
	it(`keeps ${path} stable when resizing across the mobile breakpoint`, () => {
		const warnings: string[] = [];
		cy.viewport(path === '/' ? 1280 : 390, 844);
		cy.basePageSetup({ seed: 47021, isLoggedIn: true, plexAccountCount: 1, plexServerCount: 1, plexMovieLibraryCount: 1, movieCount: 30, movieDownloadTask: 2 });
		cy.visit(route(path), {
			onBeforeLoad(win) {
				win.addEventListener('error', (event) => {
					if (event.message.startsWith('ResizeObserver loop')) warnings.push(event.message);
				});
			},
		});
		cy.getCy('page-load-completed').should('be.visible');
		if (path === '/downloads') cy.getCy('download-mobile-list').first().should('be.visible');
		for (const width of [390, 1024, 1280, 390]) {
			cy.viewport(width, 844);
			cy.window().then((win) => new Cypress.Promise<void>((resolve) => win.requestAnimationFrame(() => win.requestAnimationFrame(() => resolve()))));
			cy.get('header.app-bar').should(($header) => {
				expect($header[0]!.getBoundingClientRect().height).to.be.within(44, 80);
			});
		}
		cy.then(() => expect(warnings, JSON.stringify(warnings)).to.have.length(0));
	});
}
