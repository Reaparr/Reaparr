import { describe, beforeAll, beforeEach, test, expect } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { PlexAccountPaths } from '@api-urls';
import { generatePlexAccount, generateResultDTO } from '@mock';
import { PlexSubscriptionStatus } from '@dto';
import { useAccountDialogStore, useAccountStore } from '@store';

describe('AccountDialogStore subscription details', () => {
	let { mock } = baseVars();

	beforeAll(() => {
		baseSetup();
	});

	beforeEach(() => {
		mock = getAxiosMock();
		setActivePinia(createPinia());
	});

	test('Should show the stored subscription and clear only the draft when credentials change', () => {
		const account = generatePlexAccount({
			id: 13,
			config: { seed: 713 },
			partialData: {
				customAuthenticationToken: '',
				isValidated: true,
				subscriptionStatus: PlexSubscriptionStatus.PlexPass,
			},
		});
		const accountStore = useAccountStore();
		accountStore.accounts = [account];
		const accountDialogStore = useAccountDialogStore();
		accountDialogStore.openDialog({ accountId: account.id });
		expect(accountDialogStore.subscriptionStatus).toBe(PlexSubscriptionStatus.PlexPass);

		accountDialogStore.username = 'edited-user';
		expect(accountStore.getAccount(account.id)?.subscriptionStatus).toBe(PlexSubscriptionStatus.PlexPass);
		expect(accountDialogStore.isValidated).toBe(false);
		expect(accountDialogStore.subscriptionStatus).toBe(PlexSubscriptionStatus.Unknown);
	});

	test('Should populate subscription details when credential validation succeeds', async () => {
		// Arrange
		const accountDialogStore = useAccountDialogStore();
		accountDialogStore.openDialog({ accountId: 0 });
		accountDialogStore.displayName = 'New Pass Account';
		accountDialogStore.username = 'pass-user';
		accountDialogStore.password = 'pass-secret';
		mock.onPost(PlexAccountPaths.validatePlexCredentialsEndpoint()).reply(200, generateResultDTO({
			is2Fa: false,
			authenticationToken: 'token-123',
			clientId: 'client-123',
			email: 'pass@test.dev',
			isUnAuthorized: false,
			isValidated: true,
			password: 'pass-secret',
			plexId: 99,
			title: 'Pass User',
			username: 'pass-user',
			uuid: 'uuid-99',
			validatedAt: '2026-04-05T00:00:00Z',
			subscriptionStatus: PlexSubscriptionStatus.RemoteWatchPass,
		}));

		// Act
		const result = subscribeSpyTo(accountDialogStore.validatePlexAccount());
		await result.onComplete();

		// Assert
		expect(accountDialogStore.subscriptionStatus).toBe(PlexSubscriptionStatus.RemoteWatchPass);
	});
});
