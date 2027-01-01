import { describe, beforeAll, beforeEach, test, expect, vi } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { Subject } from 'rxjs';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { PlexAccountPaths, PlexLibraryPaths, PlexServerPaths } from '@api-urls';
import { generateFailedResultDTO, generatePlexAccount, generateResultDTO } from '@mock';
import { DialogType } from '@enums';
import { useAccountDialogStore, useAccountStore, useDialogStore } from '@store';
import { PlexSubscriptionStatus, type PlexAccountDTO } from '@dto';
import type { ResultDTO } from '@interfaces';
import { FrontendTelemetryAction, FrontendTelemetryEvent } from '@composables/telemetry/events';

const { capture } = vi.hoisted(() => ({ capture: vi.fn() }));
beforeEach(async () => {
	const { createTelemetry } = await import('@composables/telemetry/createTelemetry');
	Object.assign(useNuxtApp().$telemetry, createTelemetry({ capture }));
});

describe('AccountDialogStore.saveAccount()', () => {
	let { mock } = baseVars();

	beforeAll(() => {
		baseSetup();
	});

	beforeEach(() => {
		mock = getAxiosMock();
		setActivePinia(createPinia());
		capture.mockClear();
	});

	test.each([true, false])('Should retry a failed create and inspect only enabled accounts (enabled: %s)', async (isEnabled) => {
		// Arrange
		const account = generatePlexAccount({
			id: 99,
			partialData: {
				displayName: 'Retry account',
				isEnabled,
				is2Fa: false,
				isValidated: true,
				password: 'create-password',
				subscriptionStatus: PlexSubscriptionStatus.RemoteWatchPass,
				username: 'create-user',
			},
		});
		const accountDialogStore = useAccountDialogStore();
		accountDialogStore.openDialog({ accountId: 0 });
		accountDialogStore.isEnabled = isEnabled;
		accountDialogStore.displayName = account.displayName;
		accountDialogStore.username = account.username;
		accountDialogStore.password = account.password;
		const dialogStore = useDialogStore();
		const closeDialogSpy = vi.spyOn(dialogStore, 'closeDialog');
		mock.onPost(PlexAccountPaths.validatePlexCredentialsEndpoint()).reply(200, generateResultDTO({
			is2Fa: false,
			authenticationToken: account.authenticationToken,
			clientId: account.clientId,
			email: account.email,
			isUnAuthorized: false,
			isValidated: true,
			password: account.password,
			plexId: account.plexId,
			subscriptionStatus: account.subscriptionStatus,
			title: account.title,
			username: account.username,
			uuid: account.uuid,
			validatedAt: account.validatedAt,
		}));
		await subscribeSpyTo(accountDialogStore.validatePlexAccount()).onComplete();

		const inspections = vi.spyOn(dialogStore, 'openCheckServerConnectionsDialog');
		const failedResult = generateFailedResultDTO({ statusCode: 409 });
		const successfulResult = generateResultDTO(account);
		mock
			.onPost(PlexAccountPaths.createPlexAccountEndpoint())
			.replyOnce(200, failedResult)
			.onPost(PlexAccountPaths.createPlexAccountEndpoint())
			.reply(200, successfulResult);

		// Act
		const failedSave = subscribeSpyTo(accountDialogStore.saveAccount());
		await failedSave.onComplete();

		// Assert
		expect(failedSave.getFirstValue()).toEqual(failedResult);
		expect(accountDialogStore.displayName).toBe(account.displayName);
		expect(accountDialogStore.username).toBe(account.username);
		expect(accountDialogStore.savingLoading).toBe(false);
		expect(closeDialogSpy).not.toHaveBeenCalledWith(DialogType.AccountDialog);

		// Arrange successful retry refreshes
		mock.onGet(PlexAccountPaths.getAllPlexAccountsEndpoint()).reply(200, generateResultDTO([account]));
		mock.onGet(PlexServerPaths.getAllPlexServersEndpoint()).reply(200, generateResultDTO([]));
		mock.onGet(PlexLibraryPaths.getAllPlexLibrariesEndpoint()).reply(200, generateResultDTO([]));

		// Act successful retry
		const successfulSave = subscribeSpyTo(accountDialogStore.saveAccount());
		await successfulSave.onComplete();

		// Assert successful retry
		expect(successfulSave.getFirstValue()).toEqual(successfulResult);
		expect(closeDialogSpy).toHaveBeenCalledWith(DialogType.AccountDialog);
		expect(accountDialogStore.savingLoading).toBe(false);
		expect(useAccountStore().getAccount(account.id)?.isEnabled).toBe(isEnabled);
		const creates = mock.history.post.filter((request) => request.url === PlexAccountPaths.createPlexAccountEndpoint());
		expect(creates.map((request) => JSON.parse(request.data).subscriptionStatus)).toEqual([
			PlexSubscriptionStatus.RemoteWatchPass, PlexSubscriptionStatus.RemoteWatchPass,
		]);
		expect(inspections).toHaveBeenCalledTimes(isEnabled ? 1 : 0);
		if (isEnabled) expect(inspections).toHaveBeenCalledWith({ accountId: account.id });
		expect(capture.mock.calls).toEqual([
			[FrontendTelemetryEvent.FrontendAccountInteraction, {
				action: FrontendTelemetryAction.ValidateCredentials,
				account_id: 0,
				is_new_account: true,
			}],
			[FrontendTelemetryEvent.FrontendAccountInteraction, {
				action: FrontendTelemetryAction.Save,
				account_id: 0,
				is_new_account: true,
				is_auth_token_mode: false,
			}],
			[FrontendTelemetryEvent.FrontendAccountInteraction, {
				action: FrontendTelemetryAction.Save,
				account_id: 0,
				is_new_account: true,
				is_auth_token_mode: false,
			}],
		]);
		expect(JSON.stringify(capture.mock.calls)).not.toContain('create-password');
	});

	test('Should submit the Plex Pass status from manual token validation without validating again', async () => {
		// Arrange
		const dialog = useAccountDialogStore();
		dialog.openDialog({ accountId: 0 });
		dialog.isAuthTokenMode = true;
		dialog.displayName = 'Token account';
		dialog.customAuthenticationToken = 'manual-token-1234567';
		const account = generatePlexAccount({
			id: 99,
			config: { seed: 109 },
			partialData: {
				customAuthenticationToken: dialog.customAuthenticationToken,
				isValidated: true,
				subscriptionStatus: PlexSubscriptionStatus.PlexPass,
			},
		});
		mock.onPost(PlexAccountPaths.validatePlexTokenEndpoint()).reply(200, generateResultDTO({ ...account, isUnAuthorized: false }));
		mock.onPost(PlexAccountPaths.createPlexAccountEndpoint()).reply(201, generateResultDTO(account));
		mock.onGet(PlexAccountPaths.getAllPlexAccountsEndpoint()).reply(200, generateResultDTO([account]));
		mock.onGet(PlexServerPaths.getAllPlexServersEndpoint()).reply(200, generateResultDTO([]));
		mock.onGet(PlexLibraryPaths.getAllPlexLibrariesEndpoint()).reply(200, generateResultDTO([]));

		// Act
		await subscribeSpyTo(dialog.validatePlexToken()).onComplete();
		await subscribeSpyTo(dialog.saveAccount()).onComplete();

		// Assert
		expect(mock.history.post.map((request) => request.url)).toEqual([
			PlexAccountPaths.validatePlexTokenEndpoint(), PlexAccountPaths.createPlexAccountEndpoint(),
		]);
		expect(JSON.parse(mock.history.post[1]!.data)).toMatchObject({
			customAuthenticationToken: 'manual-token-1234567',
			subscriptionStatus: PlexSubscriptionStatus.PlexPass,
		});
	});

	test.each([409, 422])('Should preserve an update draft after HTTP %i and close only after a successful retry', async (statusCode) => {
		// Arrange
		const account = generatePlexAccount({
			id: 99,
			partialData: {
				displayName: 'Updated account',
				isValidated: true,
			},
		});
		const accountStore = useAccountStore();
		accountStore.accounts = [account];
		const accountDialogStore = useAccountDialogStore();
		accountDialogStore.openDialog({ accountId: account.id });
		const dialogStore = useDialogStore();
		const closeDialogSpy = vi.spyOn(dialogStore, 'closeDialog');

		const failedResult = generateFailedResultDTO({ statusCode });
		const successfulResult = generateResultDTO(account);
		mock
			.onPut(PlexAccountPaths.updatePlexAccountByIdEndpoint())
			.replyOnce(statusCode, failedResult)
			.onPut(PlexAccountPaths.updatePlexAccountByIdEndpoint())
			.reply(200, successfulResult);

		// Act
		const failedSave = subscribeSpyTo(accountDialogStore.saveAccount());
		await failedSave.onComplete();

		// Assert
		expect(failedSave.getFirstValue()).toEqual(failedResult);
		expect(accountDialogStore.displayName).toBe(account.displayName);
		expect(accountDialogStore.username).toBe(account.username);
		expect(accountDialogStore.savingLoading).toBe(false);
		expect(closeDialogSpy).not.toHaveBeenCalledWith(DialogType.AccountDialog);

		// Arrange successful retry refreshes
		mock.onGet(PlexAccountPaths.getAllPlexAccountsEndpoint()).reply(200, generateResultDTO([account]));
		mock.onGet(PlexServerPaths.getAllPlexServersEndpoint()).reply(200, generateResultDTO([]));
		mock.onGet(PlexLibraryPaths.getAllPlexLibrariesEndpoint()).reply(200, generateResultDTO([]));

		// Act successful retry
		const successfulSave = subscribeSpyTo(accountDialogStore.saveAccount());
		await successfulSave.onComplete();

		// Assert successful retry
		expect(successfulSave.getFirstValue()).toEqual(successfulResult);
		expect(closeDialogSpy).toHaveBeenCalledWith(DialogType.AccountDialog);
		expect(accountDialogStore.savingLoading).toBe(false);
	});

	test.each([
		{ scenario: 'a new account draft is reopened', firstId: 0, nextId: 0, failOld: false },
		{ scenario: 'the same saved account is reopened', firstId: 9, nextId: 9, failOld: false },
		{ scenario: 'another saved account is opened', firstId: 9, nextId: 10, failOld: false },
		{ scenario: 'an old update errors after switching accounts', firstId: 9, nextId: 10, failOld: true },
	])('Should preserve the newer draft and pending save when $scenario', async ({ firstId, nextId, failOld }) => {
		// Arrange
		const account = generatePlexAccount({
			id: 9,
			config: { seed: 109 },
			partialData: {
				displayName: 'Original account',
				username: 'original-user',
				password: 'OriginalPassword123!',
				customAuthenticationToken: '',
				is2Fa: false,
				isValidated: true,
			},
		});
		const accounts = useAccountStore();
		accounts.accounts = [account, { ...account, id: 10, displayName: 'Other account' }];
		const dialog = useAccountDialogStore();
		const oldSave = new Subject<ResultDTO<PlexAccountDTO>>();
		const currentSave = new Subject<ResultDTO<PlexAccountDTO>>();
		vi.spyOn(accounts, firstId === 0 ? 'createPlexAccount' : 'updatePlexAccount')
			.mockReturnValueOnce(oldSave).mockReturnValueOnce(currentSave);
		const closeSpy = vi.spyOn(useDialogStore(), 'closeDialog');
		mock.onPost(PlexAccountPaths.validatePlexCredentialsEndpoint()).reply(200, generateResultDTO({
			...account,
			isUnAuthorized: false,
		}));
		const openAccount = async (accountId: number) => {
			dialog.openDialog({ accountId });
			if (accountId !== 0) return;
			dialog.displayName = account.displayName;
			dialog.username = account.username;
			dialog.password = account.password;
			await subscribeSpyTo(dialog.validatePlexAccount()).onComplete();
		};
		await openAccount(firstId);
		const oldRequest = subscribeSpyTo(dialog.saveAccount(), { expectErrors: failOld });
		dialog.closeDialog();
		await openAccount(nextId);
		const currentRequest = subscribeSpyTo(dialog.saveAccount());
		dialog.displayName = 'Newer unsaved edits';
		closeSpy.mockClear();
		expect(dialog.savingLoading).toBe(true);

		// Act
		if (failOld) {
			oldSave.error(new Error('Old update failed'));
		} else {
			oldSave.next(generateResultDTO(account));
			oldSave.complete();
			await oldRequest.onComplete();
		}

		// Assert
		expect(dialog.id).toBe(nextId);
		expect(dialog.displayName).toBe('Newer unsaved edits');
		expect(dialog.savingLoading).toBe(true);
		expect(closeSpy).not.toHaveBeenCalled();

		// Act: the current request still owns its loading state and failed draft.
		currentSave.next(generateFailedResultDTO({ statusCode: 409 }));
		currentSave.complete();
		await currentRequest.onComplete();

		// Assert
		expect(dialog.id).toBe(nextId);
		expect(dialog.displayName).toBe('Newer unsaved edits');
		expect(dialog.savingLoading).toBe(false);
		expect(closeSpy).not.toHaveBeenCalled();
	});
});
