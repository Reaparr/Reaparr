import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';

import { createApp, nextTick, reactive, type App } from 'vue';
import { waitFor } from '@testing-library/dom';
import { createI18n } from 'vue-i18n';
import { Quasar } from 'quasar';
import UpdateAvailableDialog from '@components/Dialogs/UpdateAvailableDialog.vue';
import messages from '@/lang/en-US.json';
import { FrontendTelemetryAction, FrontendTelemetryEvent } from '@composables/telemetry/events';

const { capture } = vi.hoisted(() => ({ capture: vi.fn() }));
beforeEach(async () => {
	const { createTelemetry } = await import('@composables/telemetry/createTelemetry');
	Object.assign(useNuxtApp().$telemetry, createTelemetry({ capture }));
});

const { updateStore: rawUpdateStore, globalStore } = vi.hoisted(() => ({
	updateStore: {
		newestVersion: '1.2.3',
		releaseNotes: [{ version: '1.2.3', releaseDate: '2026-10-04T00:00:00Z', notes: '# Fixed\n\nRelease details.', isDevRelease: false }],
		hasUpdateAvailable: true,
		isApplyingUpdate: false,
		isDownloading: false,
		downloadProgress: 0,
		downloadAndApplyUpdate: vi.fn(),
	},
	globalStore: {
		version: '1.0.0',
		isDockerMode: true,
	},
}));

const updateStore = reactive(rawUpdateStore);

vi.mock('@store', async (importOriginal) => ({
	...await importOriginal<object>(),
	useUpdateStore: () => updateStore,
}));

vi.mock('@store/globalStore', () => ({
	useGlobalStore: () => globalStore,
}));

vi.mock('@components/Common/QCardDialog.vue', () => ({
	default: { template: '<section><slot name="title"/><slot/><slot name="actions"/></section>' },
}));

describe('UpdateAvailableDialog', () => {
	let app: App;
	const releaseNotes = updateStore.releaseNotes;

	afterEach(() => {
		app?.unmount();
		updateStore.releaseNotes = releaseNotes;
		updateStore.newestVersion = '1.2.3';
		updateStore.downloadAndApplyUpdate.mockClear();
		globalStore.isDockerMode = true;
		capture.mockClear();
	});

	async function renderDialog() {
		const container = document.createElement('div');
		app = createApp(UpdateAvailableDialog)
			.use(Quasar)
			.use(createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages }, missingWarn: false, fallbackWarn: false }));
		app.mount(container);
		await nextTick();
		return container;
	}

	test('Should render release notes as markdown', async () => {
		// Arrange / Act
		const container = await renderDialog();

		// Assert
		expect(container.querySelector('.update-dialog__notes h1')?.textContent).toBe('Fixed');
		expect(container.querySelector('.update-dialog__notes p')?.textContent).toBe('Release details.');
	});

	test('Should capture a deliberate release selection without release-note content', async () => {
		// Arrange
		updateStore.releaseNotes = [
			...releaseNotes,
			{ version: '1.2.2', releaseDate: '2026-10-03T00:00:00Z', notes: 'private release details', isDevRelease: false },
		];
		const container = await renderDialog();
		const tabs = container.querySelectorAll<HTMLElement>('.update-dialog__tab');

		// Act
		tabs[1]?.click();
		await nextTick();

		// Assert
		expect(capture).toHaveBeenCalledWith(FrontendTelemetryEvent.FrontendUpdateInteraction, {
			action: FrontendTelemetryAction.ChooseRelease,
			release_index: 1,
		});
		expect(JSON.stringify(capture.mock.calls)).not.toContain('private release details');
	});

	test('Should clamp the selected release when notes shrink', async () => {
		// Arrange
		updateStore.releaseNotes = [
			...releaseNotes,
			{ version: '1.2.2', releaseDate: '2026-10-03T00:00:00Z', notes: 'Older release.', isDevRelease: false },
			{ version: '1.2.1', releaseDate: '2026-10-02T00:00:00Z', notes: 'Oldest release.', isDevRelease: false },
		];
		const container = await renderDialog();
		container.querySelectorAll<HTMLElement>('.update-dialog__tab')[2]!.click();
		await waitFor(() => expect(container.querySelector('.update-dialog__panel-version')?.textContent).toBe('1.2.1'));

		updateStore.releaseNotes = updateStore.releaseNotes.slice(0, 2);
		await waitFor(() => expect(container.querySelector('.update-dialog__panel-version')?.textContent).toBe('1.2.2'));
		updateStore.releaseNotes = releaseNotes;
		await waitFor(() => expect(container.querySelector('.update-dialog__panel-version')?.textContent).toBe('1.2.3'));
	});

	test('Should select the newest release when the target version changes', async () => {
		// Arrange
		updateStore.releaseNotes = [
			...releaseNotes,
			{ version: '1.2.2', releaseDate: '2026-10-03T00:00:00Z', notes: 'Older release.', isDevRelease: false },
		];
		const container = await renderDialog();
		container.querySelectorAll<HTMLElement>('.update-dialog__tab')[1]!.click();
		await waitFor(() => expect(container.querySelector('.update-dialog__panel-version')?.textContent).toBe('1.2.2'));

		updateStore.newestVersion = '1.2.4';
		await waitFor(() => expect(container.querySelector('.update-dialog__panel-version')?.textContent).toBe('1.2.3'));
	});

	test('Should show the supplied target version when release notes are unavailable', async () => {
		// Arrange
		updateStore.newestVersion = '1.2.4';
		updateStore.releaseNotes = [];

		// Act
		const container = await renderDialog();

		// Assert
		expect(container.querySelector('.update-dialog__title-versions')?.textContent).toContain('1.2.4');
		expect(container.querySelector('.update-dialog__title-versions')?.textContent).not.toContain('?');
		expect(container.querySelector('.update-dialog__notes')).toBeNull();
	});
});
