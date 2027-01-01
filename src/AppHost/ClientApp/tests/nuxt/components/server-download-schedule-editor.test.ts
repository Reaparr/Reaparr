import { useNuxtApp } from '#app';
import { fireEvent, getByRole, waitFor } from '@testing-library/dom';
import { h, nextTick, render } from 'vue';
import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { Subject, of } from 'rxjs';
import { baseSetup, getAxiosMock } from '@services-test-base';
import { generateFailedResultDTO, generatePlexServers, generateResultDTO } from '@mock';
import { PlexServerPaths } from '@api-urls';
import { useServerStore, useSettingsStore } from '@store';
import { DOWNLOAD_SCHEDULE_PAUSE } from '@composables/download-schedule';
import type { PlexServerDTO, ServerDownloadSchedule } from '@dto';
import ServerDownloadScheduleEditor from '@/components/Dialogs/ServerDialog/Tabs/ServerDownloadScheduleEditor.vue';
import { showErrorNotification } from '@composables/notification';

vi.mock('@composables/notification', () => ({ showErrorNotification: vi.fn() }));

describe('ServerDownloadScheduleEditor', () => {
	let container: HTMLElement;
	let store: ReturnType<typeof useSettingsStore>;
	let servers: ReturnType<typeof useServerStore>;
	let mock: ReturnType<typeof getAxiosMock>;

	beforeAll(() => baseSetup());
	beforeEach(() => {
		mock = getAxiosMock();
		store = useNuxtApp().vueApp.runWithContext(() => useSettingsStore());
		store.$reset();
		store.dateTimeSettings.timeZone = 'UTC';
		store.debugSettings.maskServerNames = false;
		servers = useNuxtApp().vueApp.runWithContext(() => useServerStore());
	});
	afterEach(() => {
		if (container) {
			render(null, container);
			container.remove();
		}
		document.querySelectorAll('.q-dialog, .q-menu').forEach((element) => element.remove());
		servers.$reset();
		store.$reset();
		mock.restore();
		vi.restoreAllMocks();
	});

	async function mountEditor(server: PlexServerDTO, schedule: ServerDownloadSchedule | null, onSaved = vi.fn(), dialogOnly = false) {
		servers.servers = [server];
		store.serverSettings.data.push({
			machineIdentifier: server.machineIdentifier,
			plexServerName: 'Test server',
			allowStreamDownloader: false,
			downloadSchedule: schedule,
		});
		container = document.createElement('div');
		document.body.append(container);
		const vnode = h(ServerDownloadScheduleEditor, { plexServer: server, onSaved, dialogOnly });
		vnode.appContext = useNuxtApp().vueApp._context;
		render(vnode, container);
		await nextTick();
		return onSaved;
	}

	function getControl<T extends Element = HTMLElement>(selector: string): T {
		const element = container.querySelector<T>(selector);
		if (!element) throw new Error(`Missing element: ${selector}`);
		return element;
	}

	function bodyControl<T extends Element = HTMLElement>(selector: string): T {
		const element = document.body.querySelector<T>(selector);
		if (!element) throw new Error(`Missing body element: ${selector}`);
		return element;
	}

	async function waitForBodyControl(selector: string): Promise<HTMLElement> {
		return waitFor(() => {
			const element = document.body.querySelector<HTMLElement>(selector);
			if (!element) throw new Error(`Missing body element: ${selector}`);
			return element;
		});
	}

	async function openEditor() {
		fireEvent.click(getControl('[data-cy="server-download-schedule-edit"]'));
		await waitForBodyControl('[data-cy="download-schedule-editor"]');
	}

	function saveStatus() {
		return bodyControl('[data-cy="schedule-save-status"]').textContent?.trim();
	}

	test('Opens the selected server schedule directly without changing its settings', async () => {
		const server = generatePlexServers({ config: { seed: 77911, plexServerCount: 1 } })[0]!;
		await mountEditor(server, { enabled: true, useReaparrTime: true, days: {} }, vi.fn(), true);
		await waitForBodyControl('[data-cy="download-schedule-editor"]');
		expect(bodyControl('#server-schedule-editor-title').textContent).toContain(servers.getServerName(server.id));
		expect(container.querySelector('[data-cy="server-download-schedule-enabled"]')).toBeNull();
		fireEvent.click(bodyControl('[data-cy="server-download-schedule-dialog-close"]'));
		await waitFor(() => expect(document.querySelector('[data-cy="server-download-schedule-dialog"]')).toBeNull());
		expect(mock.history.put).toEqual([]);
	});

	test('Should open the editor, detect server time and apply a disabled schedule once while saving', async () => {
		// Arrange
		const server = generatePlexServers({ config: { seed: 77901, plexServerCount: 1 } })[0]!;
		const locationPath = PlexServerPaths.getPlexServerLocationEndpoint(server.id);
		mock.onGet(locationPath).reply(200, generateResultDTO({ timeZone: 'Europe/Amsterdam' }));
		const onSaved = await mountEditor(server, null);
		expect(mock.history.get).toEqual([]);
		expect(getControl('[data-cy="server-download-schedule-enabled"]').getAttribute('aria-checked')).toBe('false');

		// Act: opening the editor requests the detected location once and defaults to server time.
		await openEditor();
		await waitFor(() => expect(bodyControl('.schedule-timezone').textContent?.trim()).toMatch(/^Europe\/Amsterdam \(UTC\+0[12]:00\)$/));
		expect(mock.history.get.map((request) => request.url)).toEqual([locationPath]);
		const dialog = bodyControl('[data-cy="server-download-schedule-dialog"]');
		expect(getByRole(dialog, 'heading', { level: 2 }).textContent).toContain('Test server');
		expect(dialog.querySelector('[data-cy="server-download-schedule-timezone"]')).toBeNull();
		expect(dialog.querySelector('.dialog-container-actions')).toBeNull();
		expect(saveStatus()).toBe('');

		const pending = new Subject<boolean>();
		const save = vi.spyOn(store, 'saveServerDownloadSchedule').mockReturnValue(pending.asObservable());
		const nextDays = { Monday: { '09:00': DOWNLOAD_SCHEDULE_PAUSE, '09:30': null } };
		const savedSchedule = vi.spyOn(useNuxtApp().$telemetry, 'downloadScheduleSaved');
		expect(getByRole(dialog, 'radio', { name: 'Paused' }).getAttribute('aria-checked')).toBe('true');
		fireEvent.click(bodyControl('[data-cy="schedule-cell-0-18"]'));
		await nextTick();

		// Assert: applying creates a disabled custom schedule and ignores repeat work while busy.
		expect(save).toHaveBeenCalledExactlyOnceWith(server.machineIdentifier, {
			enabled: false,
			useReaparrTime: false,
			days: nextDays,
		});
		expect(dialog.querySelector('[data-cy="server-download-schedule-reset"]')).toBeNull();
		expect(saveStatus()).toBe('Saving…');
		expect(bodyControl<HTMLButtonElement>('[data-cy="server-download-schedule-dialog-close"]').disabled).toBe(true);
		fireEvent.click(bodyControl('[data-cy="schedule-cell-0-18"]'));
		await nextTick();
		expect(save).toHaveBeenCalledTimes(1);

		expect(savedSchedule).not.toHaveBeenCalled();
		pending.next(true);
		pending.complete();
		await waitFor(() => expect(onSaved).toHaveBeenCalledTimes(1));
		expect(savedSchedule).toHaveBeenCalledExactlyOnceWith('server', 'server_dialog', { enabled: false, useReaparrTime: false, days: nextDays }, 'apply');
		expect(getControl('[data-cy="server-download-schedule-enabled"]').getAttribute('aria-checked')).toBe('false');
		expect(bodyControl('[data-cy="server-download-schedule-dialog-enabled"]').getAttribute('aria-checked')).toBe('false');
		expect(saveStatus()).toBe('Saved');
		fireEvent.click(bodyControl('[data-cy="server-download-schedule-dialog-close"]'));
		await waitFor(() => expect(document.body.querySelector('[data-cy="download-schedule-editor"]')).toBeNull());
		await openEditor();
		expect(saveStatus()).toBe('');
		expect(bodyControl('[data-cy="schedule-cell-0-18"]').getAttribute('aria-label')).toContain('Pause');
	});

	test('Should retain the active schedule on failure, retry and edit the disabled week without enabling', async () => {
		// Arrange
		const server = generatePlexServers({ config: { seed: 77902, plexServerCount: 1 } })[0]!;
		const days = { Monday: { '09:00': 500, '17:30': null } };
		const saved: ServerDownloadSchedule = {
			enabled: true,
			useReaparrTime: true,
			days,
		};
		const onSaved = await mountEditor(server, saved);
		expect(mock.history.get).toEqual([]);
		expect(getControl('[data-cy="server-download-schedule-enabled"]').getAttribute('aria-checked')).toBe('true');
		const save = vi.spyOn(store, 'saveServerDownloadSchedule')
			.mockReturnValueOnce(of(false))
			.mockReturnValueOnce(of(true))
			.mockReturnValueOnce(of(true));

		// Act: disabling keeps the schedule data and failure keeps the draft for retry.
		fireEvent.click(getControl('[data-cy="server-download-schedule-enabled"]'));
		await nextTick();
		expect(save).toHaveBeenNthCalledWith(1, server.machineIdentifier, {
			enabled: false,
			useReaparrTime: true,
			days,
		});
		await waitFor(() => expect(getControl('[data-cy="server-download-schedule-save-error"]')).not.toBeNull());
		expect(getControl('[data-cy="server-download-schedule-enabled"]').getAttribute('aria-checked')).toBe('true');

		fireEvent.click(getControl('[data-cy="server-download-schedule-retry"]'));
		await nextTick();
		expect(save).toHaveBeenNthCalledWith(2, server.machineIdentifier, {
			enabled: false,
			useReaparrTime: true,
			days,
		});
		expect(getControl('[data-cy="server-download-schedule-enabled"]').getAttribute('aria-checked')).toBe('false');
		expect(container.querySelector('[data-cy="server-download-schedule-save-error"]')).toBeNull();
		await waitFor(() => expect(onSaved).toHaveBeenCalledTimes(1));

		// Act: editing the disabled schedule retains the grid and saves without enabling.
		await openEditor();
		expect(bodyControl('[data-cy="schedule-cell-0-18"]').getAttribute('aria-label')).toContain('500 kB/s');
		const nextDays = { ...days, Tuesday: { '10:00': 500, '10:30': null } };
		fireEvent.click(bodyControl('[data-cy="schedule-limit-mode"]'));
		await nextTick();
		const input = bodyControl<HTMLInputElement>('[data-cy="schedule-limit-input"] input');
		input.focus();
		fireEvent.input(input, { target: { value: '500' } });
		input.blur();
		await nextTick();
		fireEvent.click(bodyControl('[data-cy="schedule-cell-1-20"]'));
		await nextTick();
		expect(save).toHaveBeenNthCalledWith(3, server.machineIdentifier, {
			enabled: false,
			useReaparrTime: true,
			days: nextDays,
		});
		expect(getControl('[data-cy="server-download-schedule-enabled"]').getAttribute('aria-checked')).toBe('false');
		await waitFor(() => expect(bodyControl('[data-cy="schedule-cell-1-20"]').getAttribute('aria-label')).toContain('500 kB/s'));
		await waitFor(() => expect(onSaved).toHaveBeenCalledTimes(2));
	});

	test('Should enable directly from server settings and show the fallback warning', async () => {
		// Arrange
		const server = generatePlexServers({ config: { seed: 77903, plexServerCount: 1 } })[0]!;
		const locationPath = PlexServerPaths.getPlexServerLocationEndpoint(server.id);
		mock.onGet(locationPath).reply(200, generateFailedResultDTO());
		const onSaved = await mountEditor(server, null);
		const save = vi.spyOn(store, 'saveServerDownloadSchedule').mockReturnValue(of(true));

		// Act
		fireEvent.click(getControl('[data-cy="server-download-schedule-enabled"]'));
		await nextTick();

		// Assert
		expect(document.querySelector('[data-cy="server-download-schedule-enable-dialog"]')).toBeNull();
		expect(save).toHaveBeenCalledExactlyOnceWith(server.machineIdentifier, {
			enabled: true,
			useReaparrTime: false,
			days: {},
		});
		expect(getControl('[data-cy="server-download-schedule-enabled"]').getAttribute('aria-checked')).toBe('true');
		await waitFor(() => expect(getControl('[data-cy="server-download-schedule-warning"]').getAttribute('aria-label')).toContain('UTC'));
		await openEditor();
		expect(bodyControl('[data-cy="server-download-schedule-dialog-fallback"]').textContent).toContain('UTC (UTC+00:00)');
		expect(onSaved).toHaveBeenCalledTimes(1);
	});

	test('Should toggle the schedule inside the editor without losing the saved week or clock', async () => {
		// Arrange
		const server = generatePlexServers({ config: { seed: 77904, plexServerCount: 1 } })[0]!;
		const saved = { enabled: false, useReaparrTime: true, days: { Monday: { '09:00': 500 } } };
		await mountEditor(server, saved);
		const save = vi.spyOn(store, 'saveServerDownloadSchedule').mockReturnValue(of(true));
		await openEditor();
		const dialog = bodyControl('[data-cy="server-download-schedule-dialog"]');
		const toggle = getByRole(dialog, 'switch', { name: 'Enable schedule' });
		const outerToggle = getControl('[data-cy="server-download-schedule-enabled"]');

		// Act
		fireEvent.click(toggle);
		await nextTick();

		// Assert
		expect(save).toHaveBeenCalledExactlyOnceWith(server.machineIdentifier, { ...saved, enabled: true });
		expect(outerToggle.getAttribute('aria-checked')).toBe('true');
		expect(toggle.getAttribute('aria-checked')).toBe('true');
		expect(dialog.querySelector('[data-cy="server-download-schedule-reset"]')).toBeNull();
		expect(dialog.textContent).not.toContain('Schedule time zone');
		fireEvent.click(toggle);
		await nextTick();
		expect(save).toHaveBeenNthCalledWith(2, server.machineIdentifier, saved);
		expect(outerToggle.getAttribute('aria-checked')).toBe('false');
		expect(toggle.getAttribute('aria-checked')).toBe('false');
		expect(bodyControl('[data-cy="schedule-cell-0-18"]').getAttribute('aria-label')).toContain('500 kB/s');
	});

	test('Should save painted pauses and unlimited hours without enabling the server schedule', async () => {
		// Arrange
		const server = generatePlexServers({ config: { seed: 77911, plexServerCount: 1 } })[0]!;
		const saved = { enabled: false, useReaparrTime: true, days: { Monday: { '09:00': 500 } } };
		await mountEditor(server, saved);
		const save = vi.spyOn(store, 'saveServerDownloadSchedule').mockReturnValue(of(true));
		await openEditor();
		const dialog = bodyControl('[data-cy="server-download-schedule-dialog"]');
		const hit = vi.spyOn(document, 'elementFromPoint');
		const paint = async (mode: string, start: number, end: number) => {
			fireEvent.click(getByRole(dialog, 'radio', { name: mode }));
			await nextTick();
			const pointer = { bubbles: true, pointerType: 'mouse', isPrimary: true, pointerId: 1, button: 0 };
			const cell = bodyControl(`[data-cy="schedule-cell-0-${start}"]`);
			hit.mockReturnValue(bodyControl(`[data-cy="schedule-cell-0-${end}"]`));
			fireEvent(cell, new PointerEvent('pointerdown', pointer));
			fireEvent(cell, new PointerEvent('pointermove', pointer));
			await nextTick();
			fireEvent(cell, new PointerEvent('pointerup', pointer));
			await nextTick();
		};

		// An empty speed must not overwrite the saved rate or start a new box.
		await paint('Limited', 18, 21);
		expect(save).not.toHaveBeenCalled();
		expect(dialog.querySelectorAll('[role=gridcell][aria-selected=true]')).toHaveLength(0);
		expect(bodyControl('[data-cy="schedule-cell-0-18"]').getAttribute('aria-label')).toContain('500 kB/s');
		expect(showErrorNotification).toHaveBeenCalledWith('Enter a speed limit first.', expect.any(Number));
		expect(bodyControl('[data-cy="schedule-limit-input"]').classList.contains('highlight-border-box-active')).toBe(true);

		// Act
		await paint('Paused', 18, 21);
		fireEvent.keyDown(bodyControl('[data-cy="schedule-cell-0-18"]'), { key: 'Escape' });
		await paint('Unlimited', 21, 20);

		// Assert
		expect(save).toHaveBeenCalledTimes(2);
		expect(save).toHaveBeenLastCalledWith(server.machineIdentifier, {
			...saved, days: { Monday: { '09:00': DOWNLOAD_SCHEDULE_PAUSE, '10:00': null, '11:00': 500 } },
		});
		expect(bodyControl('[data-cy="schedule-cell-0-18"]').getAttribute('aria-label')).toContain('Pause');
		expect(bodyControl('[data-cy="schedule-cell-0-20"]').getAttribute('aria-label')).toContain('Unlimited');
		expect(bodyControl('[data-cy="schedule-cell-0-22"]').getAttribute('aria-label')).toContain('500 kB/s');
	});

	test('Should switch between the detected server clock and Reaparr time without changing wall times', async () => {
		// Arrange
		const server = generatePlexServers({ config: { seed: 77905, plexServerCount: 1 } })[0]!;
		const locationPath = PlexServerPaths.getPlexServerLocationEndpoint(server.id);
		mock.onGet(locationPath).reply(200, generateResultDTO({ timeZone: 'Asia/Tokyo' }));
		store.dateTimeSettings.timeZone = 'Europe/Amsterdam';
		const days = { Monday: { '09:00': 500, '17:30': null } };
		const saved: ServerDownloadSchedule = {
			enabled: false,
			useReaparrTime: false,
			days,
		};
		const onSaved = await mountEditor(server, saved);
		const save = vi.spyOn(store, 'saveServerDownloadSchedule').mockReturnValue(of(true));
		await openEditor();
		await waitFor(() => expect(bodyControl('.schedule-timezone').textContent?.trim()).toBe('Asia/Tokyo (UTC+09:00)'));
		const toggle = bodyControl('[data-cy="server-download-schedule-use-reaparr-time"]');
		expect(toggle.textContent).toContain('Asia/Tokyo (UTC+09:00)');
		expect(toggle.textContent).toMatch(/Europe\/Amsterdam \(UTC\+0[12]:00\)/);

		// Act & Assert: only the clock changes, not the disabled week or its saved slots.
		fireEvent.click(toggle);
		await nextTick();
		expect(save).toHaveBeenNthCalledWith(1, server.machineIdentifier, { ...saved, useReaparrTime: true });
		expect(bodyControl('.schedule-timezone').textContent?.trim()).toMatch(/^Europe\/Amsterdam \(UTC\+0[12]:00\)$/);
		fireEvent.click(toggle);
		await nextTick();
		expect(save).toHaveBeenNthCalledWith(2, server.machineIdentifier, saved);
		expect(bodyControl('.schedule-timezone').textContent?.trim()).toBe('Asia/Tokyo (UTC+09:00)');
		expect(mock.history.get.map((request) => request.url)).toEqual([locationPath]);
		expect(onSaved).toHaveBeenCalledTimes(2);
	});

	test('Should reset all server slots to Unlimited without deleting the custom schedule or changing its clock', async () => {
		// Arrange
		const server = generatePlexServers({ config: { seed: 77910, plexServerCount: 1 } })[0]!;
		const saved = {
			enabled: true, useReaparrTime: true,
			days: { Monday: { '09:00': 500 }, Sunday: { '23:30': DOWNLOAD_SCHEDULE_PAUSE } },
		};
		await mountEditor(server, saved);
		const save = vi.spyOn(store, 'saveServerDownloadSchedule').mockReturnValue(of(true));
		await openEditor();
		expect(bodyControl('[data-cy="schedule-cell-6-47"]').getAttribute('aria-label')).toContain('Pause');
		fireEvent.click(bodyControl('[data-cy="schedule-unlimited-mode"]'));
		await nextTick();

		// Act
		fireEvent.click(bodyControl('[data-cy="schedule-reset"]'));
		const confirm = await waitForBodyControl('[data-cy="confirmation-dialog-confirmation-button"]');
		expect(save).not.toHaveBeenCalled();
		fireEvent.click(confirm);
		await nextTick();

		// Assert
		expect(save).toHaveBeenCalledExactlyOnceWith(server.machineIdentifier, { ...saved, days: {} });
		expect(document.querySelectorAll('[role="gridcell"][aria-label$="Unlimited"]')).toHaveLength(336);
		expect(document.querySelectorAll('[role="gridcell"][aria-selected="true"]')).toHaveLength(0);
		expect(bodyControl('[data-cy="schedule-pause-mode"]').getAttribute('aria-checked')).toBe('true');
		expect(getControl('[data-cy="server-download-schedule-enabled"]').getAttribute('aria-checked')).toBe('true');
	});

	test.each([true, false])('Should show Reaparr time only for a confirmed masked fallback (%s)', async (usesFallbackTimeZone) => {
		const server = generatePlexServers({ config: { seed: 77912, plexServerCount: 1 } })[0]!;
		server.downloadScheduleStatus = {
			isCustom: true, isAllowed: true, usesFallbackTimeZone,
			timeZone: usesFallbackTimeZone ? 'UTC' : 'Asia/Tokyo', nextChangeAt: null,
		};
		store.debugSettings.maskServerNames = true;
		await mountEditor(server, { enabled: true, useReaparrTime: false, days: {} });
		await openEditor();

		expect(bodyControl('.schedule-timezone').textContent?.trim()).toBe(usesFallbackTimeZone ? 'UTC (UTC+00:00)' : 'Server time (masked)');
		expect(bodyControl('[data-cy="server-download-schedule-dialog"]').textContent).not.toContain('Asia/Tokyo');
		expect(mock.history.get).toEqual([]);
	});

	test('Should avoid location detection while masked or using Reaparr time and warn on fallback', async () => {
		// Arrange
		const server = generatePlexServers({ config: { seed: 77909, plexServerCount: 1 } })[0]!;
		store.debugSettings.maskServerNames = true;
		const days = { Monday: { '11:00': 700 } };
		const saved: ServerDownloadSchedule = {
			enabled: true,
			useReaparrTime: true,
			days,
		};
		const onSaved = await mountEditor(server, saved);
		expect(mock.history.get).toEqual([]);
		expect(container.querySelector('[data-cy="server-download-schedule-warning"]')).toBeNull();
		const save = vi.spyOn(store, 'saveServerDownloadSchedule').mockReturnValue(of(true));
		await openEditor();
		expect(bodyControl('.schedule-timezone').textContent?.trim()).toBe('UTC (UTC+00:00)');

		// Act: switching to server time with masked names never fetches the location.
		fireEvent.click(bodyControl('[data-cy="server-download-schedule-use-reaparr-time"]'));
		await nextTick();
		expect(save).toHaveBeenCalledExactlyOnceWith(server.machineIdentifier, {
			enabled: true,
			useReaparrTime: false,
			days,
		});
		await waitFor(() => expect(bodyControl('[data-cy="server-download-schedule-dialog-fallback"]').textContent).toMatch(/masked/i));
		expect(bodyControl('#server-schedule-editor-title').textContent).not.toContain('Test server');
		expect(bodyControl('.schedule-timezone').textContent?.trim()).toBe('Server time (masked)');
		expect(mock.history.get).toEqual([]);
		expect(getControl('[data-cy="server-download-schedule-warning"]').getAttribute('aria-label')).toMatch(/masked/i);
		expect(onSaved).toHaveBeenCalledTimes(1);
	});
});
