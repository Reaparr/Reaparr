import { headers, route } from '@fixtures';
import { generateResultDTO } from '@mock';
import { PlexAccountPaths } from '@api-urls';
import { PlexSubscriptionStatus, type PlexAccountDTO } from '@dto';

describe('Plex account subscription details', () => {
	function expectPlanTooltip(label: string) {
		// Quasar tooltips ignore pointer events, so Cypress hit testing sees the card underneath.
		cy.get('.q-tooltip').should(($tooltip) => {
			expect($tooltip.text()).to.equal(label);
			const tooltip = $tooltip[0]!;
			expect(tooltip.checkVisibility({ opacityProperty: true, visibilityProperty: true })).to.equal(true);
			const bounds = tooltip.getBoundingClientRect();
			expect(bounds.width).to.be.greaterThan(0);
			expect(bounds.height).to.be.greaterThan(0);
			expect(bounds.top).to.be.at.least(0);
			expect(bounds.bottom).to.be.at.most(tooltip.ownerDocument.documentElement.clientHeight);
		});
	}

	for (const [plan, label] of [['monthly', 'Monthly'], ['yearly', 'Yearly'], ['annual', 'Yearly']] as const) {
		it(`Should show ${label} on hover for a ${plan} Plex Pass`, () => {
			cy.basePageSetup({ plexAccountCount: 1, plexServerCount: 1 }).then(({ plexAccounts }) => {
				const account = {
					...plexAccounts[0]!,
					isValidated: true,
					subscriptionStatus: PlexSubscriptionStatus.Active,
					hasPlexPass: true,
					subscriptionPlan: plan,
				};
				cy.intercept('GET', PlexAccountPaths.getAllPlexAccountsEndpoint(), { statusCode: 200, body: generateResultDTO([account]), ...headers }).as('getPlans');
				cy.visit(route('/settings/accounts'));
				cy.wait('@getPlans');
				cy.getCy(`account-card-id-${account.id}`).contains('.q-chip', 'Plex Pass').trigger('mouseenter');
				expectPlanTooltip(label);
			});
		});
	}
	it('Should show live pass chips in the account header without a details table', () => {
		cy.basePageSetup({
			plexAccountCount: 3,
			plexServerCount: 1,
		}).then(({ plexAccounts }) => {
			const plexPassAccount: PlexAccountDTO = {
				...plexAccounts[0]!,
				displayName: 'Plex Pass Account',
				isValidated: true,
				subscriptionStatus: PlexSubscriptionStatus.Active,
				hasPlexPass: true,
				hasRemoteWatchPass: true,
				subscriptionDescription: 'Plex Pass',
				subscriptionPlan: 'lifetime',
				subscribedAt: '2020-05-15T00:00:00Z',
			};
			const remoteWatchAccount: PlexAccountDTO = {
				...plexAccounts[1]!,
				displayName: 'Remote Watch Account',
				isValidated: true,
				subscriptionStatus: PlexSubscriptionStatus.Active,
				hasPlexPass: false,
				hasRemoteWatchPass: true,
				subscriptionDescription: 'Remote Watch Pass',
				subscriptionPlan: 'monthly',
				subscribedAt: '2025-05-01T00:00:00Z',
			};
			const freeAccount: PlexAccountDTO = {
				...plexAccounts[2]!,
				displayName: 'Free Account',
				isValidated: true,
				subscriptionStatus: PlexSubscriptionStatus.Inactive,
				hasPlexPass: false,
				hasRemoteWatchPass: false,
				subscriptionDescription: null,
				subscriptionPlan: null,
				subscribedAt: null,
			};

			const liveAccounts = [plexPassAccount, remoteWatchAccount, freeAccount];

			cy.intercept('GET', PlexAccountPaths.getAllPlexAccountsEndpoint(), {
				statusCode: 200,
				body: generateResultDTO(liveAccounts),
				...headers,
			}).as('getAccountsWithSubscription');

			cy.intercept('GET', PlexAccountPaths.getPlexAccountByIdEndpoint(plexPassAccount.id), {
				statusCode: 200,
				body: generateResultDTO(plexPassAccount),
				...headers,
			}).as('getPlexPassAccount');

			cy.intercept('GET', PlexAccountPaths.getPlexAccountByIdEndpoint(remoteWatchAccount.id), {
				statusCode: 200,
				body: generateResultDTO(remoteWatchAccount),
				...headers,
			}).as('getRemoteWatchAccount');

			cy.visit(route('/settings/accounts'));
			cy.wait('@getAccountsWithSubscription');

			// Every configured account card displays its pass chip
			cy.getCy(`account-card-id-${plexPassAccount.id}`).should('contain.text', 'Plex Pass');
			cy.getCy(`account-card-id-${remoteWatchAccount.id}`).should('contain.text', 'Remote Watch Pass');
			cy.getCy(`account-card-id-${freeAccount.id}`).should('contain.text', 'No Pass');

			cy.getCy(`account-card-id-${plexPassAccount.id}`).contains('.q-chip', 'Plex Pass').as('cardPass');
			cy.get('@cardPass').trigger('mouseenter');
			expectPlanTooltip('Lifetime');
			cy.get('@cardPass').trigger('mouseleave');
			cy.get('.q-tooltip').should('not.exist');
			cy.getCy(`account-card-id-${plexPassAccount.id}`).should('not.contain.text', 'Remote Watch Pass').click();
			cy.wait('@getPlexPassAccount');
			cy.getCy('account-dialog-form').within(() => {
				cy.get('.dialog-container-title').within(() => {
					cy.getCy('account-subscription-pass-chip-plex-pass').should('be.visible').and('contain.text', 'Plex Pass');
					cy.getCy('account-subscription-pass-chip-remote-watch-pass').should('not.exist');
					cy.getCy('dialog-close-button').should('be.visible');
				});
				cy.get('.account-details-table').should('not.exist');
			});

			cy.getCy('account-subscription-pass-chip-plex-pass').trigger('mouseenter');
			expectPlanTooltip('Lifetime');
			cy.getCy('account-subscription-pass-chip-plex-pass').trigger('mouseleave');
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
			cy.wait('@getRemoteWatchAccount');
			cy.getCy('account-subscription-pass-chip-remote-watch-pass')
				.should('be.visible')
				.and('contain.text', 'Remote Watch Pass');
			cy.getCy('account-subscription-plan').should('not.exist');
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
				subscriptionStatus: PlexSubscriptionStatus.Active,
				hasPlexPass: false,
				hasRemoteWatchPass: true,
				subscriptionDescription: 'Remote Watch Pass',
				subscriptionPlan: 'yearly',
				subscribedAt: '2025-05-01T00:00:00Z',
			},
		}).as('validateToken');

		cy.getCy('account-dialog-validate-button').click();
		cy.wait('@validateToken');

		// AccountTokenValidateDialog shows subscription details
		cy.getCy('auth-token-validation-dialog').should('be.visible');
		cy.getCy('auth-token-validation-dialog')
			.find('[data-cy="account-subscription-pass-chip-remote-watch-pass"]')
			.should('be.visible');
		cy.getCy('auth-token-validation-dialog')
			.find('[data-cy="account-subscription-plan"]')
			.should('contain.text', 'Remote Watch Pass (Yearly)');

		cy.getCy('auth-token-validation-dialog-hide-button').click();

		cy.getCy('account-dialog-passes')
			.find('[data-cy="account-subscription-pass-chip-remote-watch-pass"]')
			.should('be.visible');
	});
});
