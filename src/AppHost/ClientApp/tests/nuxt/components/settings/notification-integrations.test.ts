import IntegrationDialog from '@components/Dialogs/Integrations/IntegrationDialog.vue';
import IntegrationOverview from '@components/Views/Settings/Integrations/IntegrationOverview.vue';
import { mount } from '@vue/test-utils';
import { beforeEach, describe, expect, it, vi } from 'vitest';
import { of, Subject } from 'rxjs';
import { IntegrationType, TestConnectionStatus } from '@dto';
import { createI18n } from 'vue-i18n';
import type { SetupContext } from 'vue';
import { useDialogStore } from '@store';
import { createPinia, setActivePinia } from 'pinia';
import type * as Api from '@api';
import messages from '@/lang/en-US.json';

const { appriseApi, webhooksApi, integrationsApi } = vi.hoisted(() => {
	const client = () => ({ create: vi.fn(), update: vi.fn(), remove: vi.fn(), checkConnection: vi.fn() });
	return { appriseApi: client(), webhooksApi: client(), integrationsApi: { getEvents: vi.fn(), getWebhook: vi.fn(), getApprise: vi.fn() } };
});

const { getIntegrationsEndpoint } = vi.hoisted(() => ({ getIntegrationsEndpoint: vi.fn() }));
vi.mock('@api', async (importOriginal) => {
	const actual = await importOriginal<typeof Api>();
	return { ...actual, integrationApi: {
		...actual.integrationApi, getIntegrationsEndpoint,
		getNotificationEventsEndpoint: integrationsApi.getEvents, getWebhookIntegrationEndpoint: integrationsApi.getWebhook, getAppriseIntegrationEndpoint: integrationsApi.getApprise,
		createAppriseIntegrationEndpoint: appriseApi.create, updateAppriseIntegrationEndpoint: appriseApi.update, checkAppriseConnectionEndpoint: appriseApi.checkConnection,
		createWebhookIntegrationEndpoint: webhooksApi.create, updateWebhookIntegrationEndpoint: webhooksApi.update, checkWebhookConnectionEndpoint: webhooksApi.checkConnection,
	} };
});

const event = { eventType: 'download.completed', category: 'Downloads', title: 'Download completed' };
const secondEvent = { eventType: 'download.failed', category: 'Downloads', title: 'Download failed' };
const integration = { id: 'abc', displayName: 'Automation', enabled: true, url: 'https://example.test', disabledEvents: ['download.failed'] };
const stubs = {
	QSection: { template: '<section><slot /></section>' }, QCard: { template: '<article><slot /></article>' }, QCardSection: { template: '<div><slot /></div>' },
	QCardDialog: { name: 'QCardDialog', template: '<div><slot /><slot name="actions" /></div>' },
	OverviewCard: { template: '<button :aria-label="ariaLabel" :data-cy="cy" @click="$emit(\'click\')">{{ title }}<span v-for="chip in chips" :key="chip.value">{{ chip.value }}</span></button>', props: ['ariaLabel', 'cy', 'title', 'chips'], emits: ['click'] },
	ConfirmationDialog: true, DeleteButton: true,
	SaveButton: { template: '<button type="button" :data-cy="cy" @click="$emit(\'click\')">Save</button>', props: ['cy'], emits: ['click'] },
	BaseButton: { template: '<button type="button" :data-cy="cy" @click="$emit(\'click\')">{{ label }}</button>', props: ['cy', 'label'], emits: ['click'] },
	QBtn: { template: '<button type="button" :data-cy="dataCy" @click="$emit(\'click\')">{{ label }}</button>', props: ['label', 'dataCy'], emits: ['click'] }, QToggle: { template: '<input type="checkbox" :checked="modelValue" @change="$emit(\'update:modelValue\', $event.target.checked)">', props: ['modelValue', 'label'] },
	QInput: { template: '<input :data-cy="dataCy" :value="modelValue" @input="$emit(\'update:modelValue\', $event.target.value)">', props: ['modelValue', 'dataCy', 'label', 'rules', 'hint', 'type'] }, QSelect: { template: '<select :data-cy="dataCy" :value="modelValue" @change="$emit(\'update:modelValue\', $event.target.value)"><option v-for="option in options" :key="option" :value="option">{{ option }}</option></select>', props: ['options', 'dataCy', 'modelValue', 'label'] },
	QForm: { template: '<form><slot /></form>', emits: ['submit'], setup(_: unknown, { emit, expose }: SetupContext<['submit']>) { expose({ submit: () => emit('submit'), validate: async () => true }); } }, QCheckbox: { template: '<label><input type="checkbox" :checked="Array.isArray(modelValue) ? modelValue.includes(val) : modelValue" :value="val" @change="$emit(\'update:modelValue\', $event.target.checked)">{{ label }}</label>', props: ['modelValue', 'val', 'label', 'indeterminate'] }, QAlert: { template: '<div><slot /></div>' },
	QTabs: { template: '<div @click="$emit(\'update:modelValue\', $event.target.value)"><slot /></div>' },
	QTab: { template: '<button type="button" :value="name">{{ label }}</button>', props: ['name', 'label'] },
	QSeparator: true, QIcon: true, QImg: true,
};

function mountSettings() {
	const pinia = createPinia();
	setActivePinia(pinia);
	const i18n = createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } });
	return mount(IntegrationOverview, { global: { stubs, plugins: [pinia, i18n] } });
}

describe('notification integrations settings', () => {
	beforeEach(() => {
		vi.clearAllMocks();
		integrationsApi.getEvents.mockReturnValue(of({ isSuccess: true, value: [event, secondEvent] }));
		integrationsApi.getWebhook.mockReturnValue(of({ isSuccess: true, value: integration }));
		getIntegrationsEndpoint.mockReturnValue(of({ isSuccess: true, value: [] }));
	});
	it('shows startup reachability separately from delivery, disabled and unconfigured states', async () => {
		const summary = { enabled: true, configured: true, baseUrl: integration.url, type: IntegrationType.Webhook };
		const startupCheck = { status: TestConnectionStatus.Success, httpStatusCode: 204, testedAt: '2026-01-01T00:00:00Z' };
		getIntegrationsEndpoint.mockReturnValue(of({ isSuccess: true, value: [
			{ ...summary, id: '1', name: 'Alerts', type: IntegrationType.Apprise, startupCheck },
			{ ...summary, id: '2', name: 'New' },
			{ ...summary, id: '3', name: 'Post only', startupCheck: { ...startupCheck, status: TestConnectionStatus.Unknown, httpStatusCode: 405 } },
			{ ...summary, id: '4', name: 'Denied', startupCheck: { ...startupCheck, status: TestConnectionStatus.InvalidApiKey, httpStatusCode: 403 } },
			{ ...summary, id: '5', name: 'Offline', startupCheck: { ...startupCheck, status: TestConnectionStatus.ConnectionFailed, httpStatusCode: null } },
			{ ...summary, id: '6', name: 'Paused', enabled: false, startupCheck },
			{ ...summary, id: '7', name: 'Incomplete', configured: false },
			{ ...summary, id: '8', name: 'Sonarr', type: IntegrationType.Sonarr },
		] }));
		const wrapper = mountSettings();
		await wrapper.vm.$nextTick();
		expect(wrapper.findAll('[data-cy="integration-card"] span').map((chip) => chip.text())).toEqual([
			'Reachable at startup', 'Not checked', 'HEAD not supported', 'HEAD: HTTP 403',
			'Connection check failed.', 'Disabled', 'Not configured', 'Configured',
		]);
		expect(appriseApi.checkConnection).not.toHaveBeenCalled();
		expect(webhooksApi.checkConnection).not.toHaveBeenCalled();
	});
	it('retries a failed event load in the dialog without losing the draft', async () => {
		integrationsApi.getEvents.mockReturnValueOnce(of({ isSuccess: false, errors: [{ message: 'Events unavailable' }] }));
		webhooksApi.create.mockReturnValue(of({ isSuccess: true, value: integration }));
		const wrapper = mountSettings();
		await wrapper.get('[data-cy="integration-type-webhook"]').trigger('click');
		await wrapper.get('[data-cy="notification-display-name"]').setValue('My draft');
		expect(wrapper.get('[role="alert"]').text()).toContain('Events unavailable');
		await wrapper.get('[data-cy="integration-save"]').trigger('click');
		expect(webhooksApi.create).not.toHaveBeenCalled();

		await wrapper.get('[data-cy="notification-retry-events"]').trigger('click');
		await wrapper.get('[data-cy="integration-save"]').trigger('click');
		expect(webhooksApi.create).toHaveBeenCalledExactlyOnceWith(expect.objectContaining({ displayName: 'My draft' }));
	});
	it('opens a saved Webhook from the shared grid and checks it without updating', async () => {
		const summary = { id: 'abc', type: IntegrationType.Webhook, name: 'Automation', baseUrl: integration.url, enabled: true, configured: true };
		getIntegrationsEndpoint.mockReturnValue(of({ isSuccess: true, value: [summary] }));
		webhooksApi.checkConnection.mockReturnValue(of({ isSuccess: true, value: { message: 'Webhook accepted the test notification.' } }));
		const librarySync = { eventType: 'library_sync.started', category: 'Plex Library', title: 'Library sync started' };
		const libraryAccess = { eventType: 'plex_access.library_revoked', category: 'Plex Library', title: 'Library access revoked' };
		integrationsApi.getEvents.mockReturnValue(of({ isSuccess: true, value: [librarySync, event, secondEvent, libraryAccess] }));
		integrationsApi.getWebhook.mockReturnValue(of({ isSuccess: true, value: { ...integration, disabledEvents: ['download.failed', libraryAccess.eventType] } }));
		const wrapper = mountSettings();
		const open = vi.spyOn(useDialogStore(), 'openIntegrationDialog');
		await wrapper.vm.$nextTick();
		await wrapper.get('[data-cy="integration-card"][aria-label="Automation"]').trigger('click');
		expect(open).toHaveBeenCalledWith(summary);
		await wrapper.getComponent(IntegrationDialog).getComponent({ name: 'QCardDialog' }).vm.$emit('opened', summary);
		await wrapper.vm.$nextTick();
		await wrapper.get('button[value="events"]').trigger('click');
		expect(wrapper.get('[data-cy="notification-event-download.failed"] input').element).toHaveProperty('checked', false);
		const libraryGroup = wrapper.get('[data-cy="notification-category-Plex Library"]');
		expect(libraryGroup.element).toHaveProperty('indeterminate', true);
		expect(wrapper.get('[data-cy="notification-event-library_sync.started"] input').element).toHaveProperty('checked', true);
		expect(wrapper.get('[data-cy="notification-event-plex_access.library_revoked"] input').element).toHaveProperty('checked', false);
		expect(wrapper.findAll('fieldset legend').map((legend) => legend.text())).toEqual(['Downloads', 'Plex Library']);
		await wrapper.get('[data-cy="notification-url"]').setValue('https://draft.example.test');
		await wrapper.get('[data-cy="notification-header-name"]').setValue('X-Secret');
		await wrapper.get('[data-cy="notification-header-value"]').setValue('draft-secret');
		await wrapper.get('[data-cy="integration-test"]').trigger('click');
		expect(webhooksApi.checkConnection).toHaveBeenCalledWith({ url: 'https://draft.example.test', headerName: 'X-Secret', headerValue: 'draft-secret' });
		expect(webhooksApi.update).not.toHaveBeenCalled();
		expect(wrapper.text()).toContain('Webhook accepted the test notification.');
	});

	it('saves the currently open Webhook when an earlier detail request responds late', async () => {
		const current = { ...integration, id: 'current', displayName: 'Current Webhook' };
		const previousResponse = new Subject<{ isSuccess: boolean; value: typeof integration }>();
		const currentResponse = new Subject<{ isSuccess: boolean; value: typeof integration }>();
		integrationsApi.getWebhook.mockReturnValueOnce(previousResponse).mockReturnValueOnce(currentResponse);
		webhooksApi.update.mockReturnValue(of({ isSuccess: true, value: current }));
		const wrapper = mountSettings();
		const dialog = wrapper.getComponent(IntegrationDialog).getComponent({ name: 'QCardDialog' });

		dialog.vm.$emit('opened', { id: integration.id, type: IntegrationType.Webhook });
		dialog.vm.$emit('closed');
		dialog.vm.$emit('opened', { id: current.id, type: IntegrationType.Webhook });
		previousResponse.next({ isSuccess: true, value: integration });
		await wrapper.vm.$nextTick();
		expect(wrapper.find('[data-cy="notification-display-name"]').exists()).toBe(false);

		currentResponse.next({ isSuccess: true, value: current });
		await wrapper.vm.$nextTick();
		await wrapper.get('[data-cy="integration-save"]').trigger('click');
		expect(webhooksApi.update).toHaveBeenCalledExactlyOnceWith(current.id, expect.objectContaining({ displayName: current.displayName }));
	});

	it('uses the shared chooser, checks an unsaved Apprise draft and saves its edited selection', async () => {
		appriseApi.create.mockReturnValue(of({ isSuccess: true, value: integration }));
		appriseApi.checkConnection.mockReturnValue(of({ isSuccess: true, value: { message: 'Apprise accepted the test notification.' } }));
		const wrapper = mountSettings();
		await wrapper.get('[data-cy="integration-type-apprise"]').trigger('click');
		await wrapper.get('[data-cy="notification-display-name"]').setValue('Apprise alerts');
		await wrapper.get('[data-cy="notification-url"]').setValue('https://apprise.test');
		await wrapper.get('[data-cy="notification-config-id"]').setValue('alerts');
		await wrapper.get('button[value="events"]').trigger('click');
		expect(wrapper.get<HTMLInputElement>('[data-cy="notification-category-Downloads"]').element.checked).toBe(true);
		await wrapper.get('[data-cy="notification-category-Downloads"]').setValue(false);
		await wrapper.get('[data-cy="integration-test"]').trigger('click');
		expect(appriseApi.checkConnection).toHaveBeenCalledWith({ url: 'https://apprise.test', configId: 'alerts', tag: null, headerName: null, headerValue: null });
		expect(appriseApi.create).not.toHaveBeenCalled();
		await wrapper.get('[data-cy="integration-save"]').trigger('click');
		expect(appriseApi.create).toHaveBeenCalledWith(expect.objectContaining({ configId: 'alerts', disabledEvents: ['download.completed', 'download.failed'] }));
	});
});
