import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { createPinia, setActivePinia, type Pinia } from 'pinia';
import { defineComponent, nextTick } from 'vue';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { createI18n } from 'vue-i18n';
import type { VueWrapper } from '@vue/test-utils';
import { Observable, of, throwError } from 'rxjs';
import * as notifications from '@composables/notification';
import { baseSetup } from '@services-test-base';
import { generateFailedResultDTO, generatePlexServers, generateResultDTO } from '@mock';
import { plexServerApi } from '@api';
import { DialogType } from '@enums';
import type { IDialogState } from '@interfaces';
import { useAlertStore, useDialogStore, useServerStore } from '@store';
import ServerCommandsTabContent from '@/components/Dialogs/ServerDialog/Tabs/ServerCommandsTabContent.vue';
import messages from '@/lang/en-US.json';

const { capture } = vi.hoisted(() => ({ capture: vi.fn() }));
beforeEach(async () => {
	// Deferred import: telemetry must be installed after the Nuxt test environment (and its $telemetry) exists; a static import would run too early.
	const { createTelemetry } = await import('@composables/telemetry/createTelemetry');
	Object.assign(useNuxtApp().$telemetry, createTelemetry({ capture }));
});

const passthrough = defineComponent({
	template: '<div><slot /></div>',
});

const confirmationDialogStub = defineComponent({
	name: 'ConfirmationDialog',
	emits: ['confirm', 'cancel'],
	template: `<div>
		<button data-test="confirm" @click="$emit('confirm')">Confirm</button>
		<button data-test="cancel" @click="$emit('cancel')">Cancel</button>
	</div>`,
});

describe('ServerCommandsTabContent', () => {
	let pinia: Pinia;
	let wrapper: VueWrapper | undefined;
	let dialogUpdates: IDialogState[];

	beforeAll(() => {
		baseSetup();
	});

	beforeEach(() => {
		pinia = createPinia();
		setActivePinia(pinia);
		dialogUpdates = [];
		useDialogStore().dialogUpdate.subscribe((update) => dialogUpdates.push(update));
	});

	afterEach(() => {
		wrapper?.unmount();
		wrapper = undefined;
		vi.restoreAllMocks();
	});

	async function render() {
		const i18n = createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } });
		const server = generatePlexServers({ config: { seed: 263, plexServerCount: 1 } })[0]!;
		useServerStore().servers = [server];
		wrapper = await mountSuspended(ServerCommandsTabContent, {
			props: { plexServerId: server.id, isVisible: true },
			global: {
				plugins: [pinia, i18n],
				stubs: {
					HelpRow: passthrough,
					BaseButton: { props: ['label'], template: '<button>{{ label }}</button>' },
					DeleteButton: passthrough,
					RefreshModeDialog: passthrough,
					ConfirmationDialog: confirmationDialogStub,
				},
			},
		});
		return { server };
	}

	function closedDialogs() {
		return dialogUpdates.filter((update) => !update.state).map((update) => update.name);
	}

	test('Should acknowledge inspection only when the request succeeds', async () => {
		await render();
		const notify = vi.spyOn(notifications, 'showSuccessNotification').mockImplementation(() => {});
		vi.spyOn(plexServerApi, 'queueInspectPlexServerJobEndpoint')
			.mockReturnValueOnce(of(generateFailedResultDTO()))
			.mockReturnValueOnce(throwError(() => new Error('Offline')))
			.mockReturnValueOnce(of(generateResultDTO({})));
		const inspect = wrapper!.findAll('button').find((button) => button.text() === 'Inspect Server')!;
		await inspect.trigger('click');
		await inspect.trigger('click');
		expect(notify).not.toHaveBeenCalled();
		await inspect.trigger('click');
		expect(notify).toHaveBeenCalledTimes(1);
		expect(notify).toHaveBeenCalledWith('Server inspection requested.', 2000);
	});
	test('Should close both dialogs when the delete confirms success', async () => {
		// Arrange
		await render();
		vi.spyOn(plexServerApi, 'deletePlexServerEndpoint').mockReturnValue(of(generateResultDTO({})));

		// Act
		await wrapper!.find('[data-test="confirm"]').trigger('click');

		// Assert
		expect(closedDialogs()).toEqual([
			DialogType.ServerDeleteConfirmationDialog,
			DialogType.ServerSettingsDialog,
		]);
	});

	test('Should close both dialogs when an authoritative refresh removes the server while the delete is in flight', async () => {
		// Arrange
		await render();
		vi.spyOn(plexServerApi, 'deletePlexServerEndpoint').mockReturnValue(new Observable(() => {}));

		// Act
		await wrapper!.find('[data-test="confirm"]').trigger('click');
		useServerStore().servers = [];
		await nextTick();

		// Assert
		expect(closedDialogs()).toEqual([
			DialogType.ServerDeleteConfirmationDialog,
			DialogType.ServerSettingsDialog,
		]);
	});

	test('Should surface the failure, keep the dialogs open and allow a retry', async () => {
		// Arrange
		await render();
		const deleteSpy = vi.spyOn(plexServerApi, 'deletePlexServerEndpoint').mockReturnValue(of(generateFailedResultDTO({
			statusCode: 500,
			errors: [{ message: 'Failed to delete server', reasons: [], metadata: {} }],
		})));

		// Act
		await wrapper!.find('[data-test="confirm"]').trigger('click');
		await wrapper!.find('[data-test="confirm"]').trigger('click');

		// Assert
		expect(deleteSpy).toHaveBeenCalledTimes(2);
		expect(closedDialogs()).toEqual([]);
		expect(useAlertStore().alerts.map((alert) => alert.text)).toEqual(['Failed to delete server', 'Failed to delete server']);
	});

	test('Should show the localized fallback when the server returns no error detail', async () => {
		await render();
		vi.spyOn(plexServerApi, 'deletePlexServerEndpoint').mockReturnValue(of(generateFailedResultDTO({ statusCode: 500, errors: [] })));
		await wrapper!.find('[data-test="confirm"]').trigger('click');
		expect(useAlertStore().alerts[0]).toMatchObject({ title: 'Unable to delete server', text: 'The server could not be deleted.' });
		expect(closedDialogs()).toEqual([]);
	});

	test('Should not fire a duplicate delete while one is already in flight', async () => {
		// Arrange
		await render();
		const deleteSpy = vi.spyOn(plexServerApi, 'deletePlexServerEndpoint').mockReturnValue(new Observable(() => {}));

		// Act
		await wrapper!.find('[data-test="confirm"]').trigger('click');
		await wrapper!.find('[data-test="confirm"]').trigger('click');

		// Assert
		expect(deleteSpy).toHaveBeenCalledTimes(1);
	});
});
