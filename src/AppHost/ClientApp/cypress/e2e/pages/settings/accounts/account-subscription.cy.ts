import { headers, route } from '@fixtures';
import { generateResultDTO } from '@mock';
import { PlexAccountPaths } from '@api-urls';
import { PlexSubscriptionStatus, type PlexAccountDTO } from '@dto';

describe('Plex account subscription details', () => {
	it('Should show stored pass chips in the account header without fetching account details', () => {
		cy.basePageSetup({
			plexAccountCount: 3,
			plexServerCount: 1,
		}).then(({ plexAccounts }) => {
			const plexPassAccount: PlexAccountDTO = {
				...plexAccounts[0]!,
				displayName: 'Plex Pass Account',
				isValidated: true,
				subscriptionStatus: PlexSubscriptionStatus.PlexPass,
			};
			const remoteWatchAccount: PlexAccountDTO = {
				...plexAccounts[1]!,
				displayName: 'Remote Watch Account',
				isValidated: true,
				subscriptionStatus: PlexSubscriptionStatus.RemoteWatchPass,
			};
			const freeAccount: PlexAccountDTO = {
				...plexAccounts[2]!,
				displayName: 'Free Account',
				isValidated: true,
				subscriptionStatus: PlexSubscriptionStatus.None,
			};

			cy.intercept('GET', PlexAccountPaths.getAllPlexAccountsEndpoint(), {
				statusCode: 200,
				body: generateResultDTO([plexPassAccount, remoteWatchAccount, freeAccount]),
				...headers,
			}).as('getAccountsWithSubscription');

			cy.intercept('GET', PlexAccountPaths.getPlexAccountByIdEndpoint(plexPassAccount.id)).as('getPlexPassAccount');
			cy.intercept('GET', PlexAccountPaths.getPlexAccountByIdEndpoint(remoteWatchAccount.id)).as('getRemoteWatchAccount');

			cy.visit(route('/settings/accounts'));
			cy.wait('@getAccountsWithSubscription');

			// Every configured account card displays its pass chip
			cy.getCy(`account-card-id-${plexPassAccount.id}`).should('contain.text', 'Plex Pass');
			cy.getCy(`account-card-id-${remoteWatchAccount.id}`).should('contain.text', 'Remote Watch Pass');
			cy.getCy(`account-card-id-${freeAccount.id}`).should('contain.text', 'No Pass');

			cy.getCy(`account-card-id-${plexPassAccount.id}`).contains('.q-chip', 'Plex Pass').as('cardPass');
			cy.getCy(`account-card-id-${plexPassAccount.id}`).should('not.contain.text', 'Remote Watch Pass').click();
			cy.getCy('account-dialog-form').within(() => {
				cy.get('.dialog-container-title').within(() => {
					cy.getCy('account-subscription-pass-chip-plex-pass').should('be.visible').and('contain.text', 'Plex Pass');
					cy.getCy('account-subscription-pass-chip-remote-watch-pass').should('not.exist');
					cy.getCy('dialog-close-button').should('be.visible');
				});
				cy.get('.account-details-table').should('not.exist');
			});

			cy.get('@cardPass').then(($card) => {
				cy.getCy('account-dialog-passes').find('.q-chip').should(($header) => {
					expect($header.outerWidth()).to.equal($card.outerWidth());
					expect($header.outerHeight()).to.equal($card.outerHeight());
				});
			});
			cy.getCy('dialog-close-button').click();
			cy.getCy('account-dialog-form').should('not.exist');

			// Opening Remote Watch Pass account shows its own subscription details
			cy.getCy(`account-card-id-${remoteWatchAccount.id}`).click();
			cy.getCy('account-subscription-pass-chip-remote-watch-pass')
				.should('be.visible')
				.and('contain.text', 'Remote Watch Pass');
			cy.getCy('account-subscription-plan').should('not.exist');
			cy.get('@getPlexPassAccount.all').should('have.length', 0);
			cy.get('@getRemoteWatchAccount.all').should('have.length', 0);
		});
	});

	it('Should hide Account Details for a new account until validated and show subscription details in token validation dialog', () => {
		cy.basePageSetup({
			plexAccountCount: 1,
			plexServerCount: 1,
		});

		cy.visit(route('/settings/accounts'));
		cy.getCy('account-overview-add-account').click();
		cy.getCy('account-dialog-form').should('be.visible');
		cy.getCy('account-dialog-passes').should('not.exist');

		cy.getCy('account-dialog-auth-token-mode-button').click();
		cy.getCy('account-form-display-name-input').type('Token Pass User');
		cy.getCy('account-form-auth-token-input').type('12345678901234567890');

		cy.validatePlexTokenEndpoint({
			isUnAuthorized: false,
			partialData: {
				isValidated: true,
				customAuthenticationToken: '12345678901234567890',
				subscriptionStatus: PlexSubscriptionStatus.RemoteWatchPass,
			},
		}).as('validateToken');

		cy.getCy('account-dialog-validate-button').click();
		cy.wait('@validateToken');

		// AccountTokenValidateDialog shows subscription details
		cy.getCy('auth-token-validation-dialog').should('be.visible');
		cy.getCy('auth-token-validation-dialog')
			.find('[data-cy="account-subscription-pass-chip-remote-watch-pass"]')
			.should('be.visible').and('contain.text', 'Remote Watch Pass');

		cy.getCy('auth-token-validation-dialog-hide-button').click();

		cy.getCy('account-dialog-passes')
			.find('[data-cy="account-subscription-pass-chip-remote-watch-pass"]')
			.should('be.visible');
	});
});
