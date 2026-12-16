import { afterEach, beforeAll, beforeEach, describe, expect, test } from 'vitest';
import { createPinia, setActivePinia, type Pinia } from 'pinia';
import type { VueWrapper } from '@vue/test-utils';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { createI18n } from 'vue-i18n';
import { baseSetup, baseVars, getAxiosMock } from '@services-test-base';
import { generatePlexAccount } from '@mock';
import { PlexSubscriptionStatus } from '@dto';
import { useAccountDialogStore, useAccountStore } from '@store';
import AccountDetailsTable from '@/components/Dialogs/AccountDialog/AccountDetailsTable.vue';
import AccountCard from '@/components/Overviews/AccountCard.vue';
import messages from '@/lang/en-US.json';

describe('Account subscription UI components', () => {
	let { mock } = baseVars();
	let pinia: Pinia;
	let wrapper: VueWrapper | undefined;

	beforeAll(() => {
		baseSetup();
	});

	beforeEach(() => {
		mock = getAxiosMock();
		pinia = createPinia();
		setActivePinia(pinia);
	});

	afterEach(() => {
		wrapper?.unmount();
		wrapper = undefined;
		mock.restore();
	});

	function createTestI18n() {
		return createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } });
	}

	test('Should prioritize Plex Pass over Remote Watch Pass and show the plan and subscribed date', async () => {
		// Arrange
		const store = useAccountDialogStore();
		store.title = 'Main Plex';
		store.username = 'plex-user';
		store.email = 'plex@example.test';
		store.isValidated = true;
		store.validatedAt = '2026-04-03T10:00:00Z';
		store.subscriptionStatus = PlexSubscriptionStatus.Active;
		store.hasPlexPass = true;
		store.hasRemoteWatchPass = true;
		store.subscriptionDescription = 'Plex Pass';
		store.subscriptionPlan = 'lifetime';
		store.subscribedAt = '2020-05-15T00:00:00Z';

		// Act
		wrapper = await mountSuspended(AccountDetailsTable, {
			props: { showValidatedAt: true, loading: false },
			global: {
				plugins: [pinia, createTestI18n()],
			},
		});

		// Assert
		expect(wrapper.get('[data-cy="account-details-title"]').text()).toContain('Main Plex');
		expect(wrapper.get('[data-cy="account-details-username"]').text()).toContain('plex-user');
		expect(wrapper.get('[data-cy="account-details-email"]').text()).toContain('plex@example.test');
		expect(wrapper.find('[data-cy="account-subscription-pass-chip-plex-pass"]').exists()).toBe(true);
		expect(wrapper.find('[data-cy="account-subscription-pass-chip-remote-watch-pass"]').exists()).toBe(false);
		expect(wrapper.get('[data-cy="account-subscription-status"]').text()).toContain('Active');
		expect(wrapper.get('[data-cy="account-subscription-plan"]').text()).toContain('Plex Pass (Lifetime)');
		expect(wrapper.find('[data-cy="account-subscription-subscribed-at"]').exists()).toBe(true);
	});

	test('Should show loading state and hide plan/date while live subscription is loading', async () => {
		// Arrange
		const store = useAccountDialogStore();
		store.subscriptionStatus = PlexSubscriptionStatus.Active;
		store.subscriptionPlan = 'monthly';
		store.subscribedAt = '2025-05-01T00:00:00Z';

		// Act
		wrapper = await mountSuspended(AccountDetailsTable, {
			props: { loading: true },
			global: {
				plugins: [pinia, createTestI18n()],
			},
		});

		// Assert
		expect(wrapper.find('[data-cy="account-subscription-loading"]').exists()).toBe(true);
		expect(wrapper.find('[data-cy="account-subscription-plan"]').exists()).toBe(false);
		expect(wrapper.find('[data-cy="account-subscription-subscribed-at"]').exists()).toBe(false);
	});

	test.each([
		{
			label: 'Plex Pass',
			partial: { subscriptionStatus: PlexSubscriptionStatus.Active, hasPlexPass: true },
			expectedChip: 'Plex Pass',
		},
		{
			label: 'Remote Watch Pass',
			partial: { subscriptionStatus: PlexSubscriptionStatus.Active, hasRemoteWatchPass: true },
			expectedChip: 'Remote Watch Pass',
		},
		{
			label: 'No Pass',
			partial: { subscriptionStatus: PlexSubscriptionStatus.Inactive },
			expectedChip: 'No Pass',
		},
		{
			label: 'Unknown',
			partial: { subscriptionStatus: PlexSubscriptionStatus.Unknown },
			expectedChip: 'Unknown',
		},
	])('Should always render $label chip on AccountCard', async ({ partial, expectedChip }) => {
		// Arrange
		const account = generatePlexAccount({
			id: 77,
			config: { seed: 77 },
			partialData: {
				displayName: 'Test Account',
				isValidated: true,
				isEnabled: true,
				...partial,
			},
		});
		useAccountStore().accounts = [account];

		// Act
		wrapper = await mountSuspended(AccountCard, {
			props: { account },
			global: {
				plugins: [pinia, createTestI18n()],
			},
		});

		// Assert
		expect(wrapper.text()).toContain(expectedChip);
	});
});
