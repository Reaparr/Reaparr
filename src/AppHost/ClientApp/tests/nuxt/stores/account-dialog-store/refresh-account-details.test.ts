import { describe, beforeAll, beforeEach, test, expect } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { PlexAccountPaths } from '@api-urls';
import { generatePlexAccount, generateResultDTO } from '@mock';
import { PlexSubscriptionStatus, type PlexAccountDTO } from '@dto';
import { useAccountDialogStore, useAccountStore } from '@store';

describe('AccountDialogStore.refreshAccountDetails()', () => {
	let { mock } = baseVars();

	beforeAll(() => {
		baseSetup();
	});

	beforeEach(() => {
		mock = getAxiosMock();
		setActivePinia(createPinia());
	});

	function makeAccount(id: number, partialData: Partial<PlexAccountDTO> = {}): PlexAccountDTO {
		return generatePlexAccount({
			id,
			config: { seed: id + 700 },
			partialData: {
				isValidated: true,
				validatedAt: '2026-04-03T00:00:00Z',
				subscriptionStatus: PlexSubscriptionStatus.Unknown,
				hasPlexPass: false,
				hasRemoteWatchPass: false,
				subscriptionDescription: null,
				subscriptionPlan: null,
				subscribedAt: null,
				...partialData,
			},
		});
	}

	test('Should load live subscription details and sync accountStore when refreshing an open account', async () => {
		// Arrange
		const account = makeAccount(11);
		const enrichedAccount: PlexAccountDTO = {
			...account,
			subscriptionStatus: PlexSubscriptionStatus.Active,
			hasPlexPass: true,
			hasRemoteWatchPass: false,
			subscriptionDescription: 'Plex Pass',
			subscriptionPlan: 'lifetime',
			subscribedAt: '2021-05-01T00:00:00Z',
		};
		const accountStore = useAccountStore();
		accountStore.accounts = [account];
		const accountDialogStore = useAccountDialogStore();
		accountDialogStore.openDialog({ accountId: account.id });
		mock.onGet(PlexAccountPaths.getPlexAccountByIdEndpoint(account.id))
			.reply(200, generateResultDTO(enrichedAccount));

		// Act
		const result = subscribeSpyTo(accountDialogStore.refreshAccountDetails());
		await result.onComplete();

		// Assert
		expect(accountDialogStore.subscriptionLoading).toBe(false);
		expect(accountDialogStore.subscriptionStatus).toBe(PlexSubscriptionStatus.Active);
		expect(accountDialogStore.hasPlexPass).toBe(true);
		expect(accountDialogStore.hasRemoteWatchPass).toBe(false);
		expect(accountDialogStore.subscriptionDescription).toBe('Plex Pass');
		expect(accountDialogStore.subscriptionPlan).toBe('lifetime');
		expect(accountDialogStore.subscribedAt).toBe('2021-05-01T00:00:00Z');
		expect(accountStore.getAccount(account.id)?.hasPlexPass).toBe(true);
		expect(accountStore.getAccount(account.id)?.subscriptionStatus).toBe(PlexSubscriptionStatus.Active);
	});

	test('Should mark account unvalidated when live lookup invalidates a rejected token', async () => {
		// Arrange
		const account = makeAccount(12);
		const invalidatedAccount: PlexAccountDTO = {
			...account,
			isValidated: false,
			validatedAt: null,
			subscriptionStatus: PlexSubscriptionStatus.Unknown,
		};
		const accountStore = useAccountStore();
		accountStore.accounts = [account];
		const accountDialogStore = useAccountDialogStore();
		accountDialogStore.openDialog({ accountId: account.id });
		mock.onGet(PlexAccountPaths.getPlexAccountByIdEndpoint(account.id))
			.reply(200, generateResultDTO(invalidatedAccount));

		// Act
		const result = subscribeSpyTo(accountDialogStore.refreshAccountDetails());
		await result.onComplete();

		// Assert
		expect(accountDialogStore.isValidated).toBe(false);
		expect(accountDialogStore.validatedAt).toBeNull();
		expect(accountDialogStore.subscriptionStatus).toBe(PlexSubscriptionStatus.Unknown);
		expect(accountStore.getAccount(account.id)?.isValidated).toBe(false);
	});

	test('Should reset subscription details on credential edit and ignore stale live response', async () => {
		// Arrange
		const account = makeAccount(13, {
			subscriptionStatus: PlexSubscriptionStatus.Active,
			hasPlexPass: true,
			subscriptionDescription: 'Plex Pass',
			subscriptionPlan: 'yearly',
		});
		const accountStore = useAccountStore();
		accountStore.accounts = [account];
		const accountDialogStore = useAccountDialogStore();
		accountDialogStore.openDialog({ accountId: account.id });

		let resolveRequest: (response: [number, unknown]) => void = () => undefined;
		const deferred = new Promise<[number, unknown]>((resolve) => {
			resolveRequest = resolve;
		});
		mock.onGet(PlexAccountPaths.getPlexAccountByIdEndpoint(account.id)).reply(() => deferred);

		// Act
		const refreshSpy = subscribeSpyTo(accountDialogStore.refreshAccountDetails());
		accountDialogStore.username = 'edited-user';
		resolveRequest([200, generateResultDTO({
			...account,
			subscriptionStatus: PlexSubscriptionStatus.Active,
			hasRemoteWatchPass: true,
			subscriptionDescription: 'Remote Watch Pass',
		})]);
		await refreshSpy.onComplete();

		// Assert
		expect(accountDialogStore.subscriptionLoading).toBe(false);
		expect(accountDialogStore.subscriptionStatus).toBe(PlexSubscriptionStatus.Unknown);
		expect(accountDialogStore.hasPlexPass).toBe(false);
		expect(accountDialogStore.hasRemoteWatchPass).toBe(false);
		expect(accountDialogStore.subscriptionDescription).toBeNull();
		expect(accountDialogStore.subscriptionPlan).toBeNull();
		expect(accountDialogStore.subscribedAt).toBeNull();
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
			subscriptionStatus: PlexSubscriptionStatus.Active,
			hasPlexPass: false,
			hasRemoteWatchPass: true,
			subscriptionDescription: 'Remote Watch Pass',
			subscriptionPlan: 'monthly',
			subscribedAt: '2025-05-01T00:00:00Z',
		}));

		// Act
		const result = subscribeSpyTo(accountDialogStore.validatePlexAccount());
		await result.onComplete();

		// Assert
		expect(accountDialogStore.subscriptionStatus).toBe(PlexSubscriptionStatus.Active);
		expect(accountDialogStore.hasPlexPass).toBe(false);
		expect(accountDialogStore.hasRemoteWatchPass).toBe(true);
		expect(accountDialogStore.subscriptionDescription).toBe('Remote Watch Pass');
		expect(accountDialogStore.subscriptionPlan).toBe('monthly');
		expect(accountDialogStore.subscribedAt).toBe('2025-05-01T00:00:00Z');
	});
});
