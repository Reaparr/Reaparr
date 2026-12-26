import { useNuxtApp } from '#app';
import { fireEvent, getByRole, waitFor } from '@testing-library/dom';
import { h, nextTick, render } from 'vue';
import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { Subject, of } from 'rxjs';
import { baseSetup, getAxiosMock } from '@services-test-base';
import { generateFailedResultDTO, generatePlexServers, generateResultDTO } from '@mock';
import { PlexServerPaths } from '@api-urls';
import { useSettingsStore } from '@store';
import type { PlexServerDTO, ServerDownloadSchedule } from '@dto';
import ServerDownloadScheduleEditor from '@/components/Dialogs/ServerDialog/Tabs/ServerDownloadScheduleEditor.vue';

describe('ServerDownloadScheduleEditor', () => {
	let container: HTMLElement;
	let store: ReturnType<typeof useSettingsStore>;
	let mock: ReturnType<typeof getAxiosMock>;

	beforeAll(() => baseSetup());
	beforeEach(() => {
		mock = getAxiosMock();
		store = useNuxtApp().vueApp.runWithContext(() => useSettingsStore());
		store.$reset();
	});
	afterEach(() => {
		if (container) {
			render(null, container);
			container.remove();
		}
		store.$reset();
		mock.restore();
		vi.restoreAllMocks();
	});

	async function mountEditor(server: PlexServerDTO, schedule: ServerDownloadSchedule | null) {
		store.serverSettings.data.push({
			machineIdentifier: server.machineIdentifier,
			plexServerName: 'Test server',
			downloadSpeedLimit: 0,
			allowStreamDownloader: false,
			downloadSchedule: schedule,
		});
		container = document.createElement('div');
		document.body.append(container);
		const vnode = h(ServerDownloadScheduleEditor, { plexServer: server });
		vnode.appContext = useNuxtApp().vueApp._context;
		render(vnode, container);
		await nextTick();
	}

	function getControl<T extends Element = HTMLElement>(selector: string): T {
		const element = container.querySelector<T>(selector);
		if (!element) throw new Error(`Missing element: ${selector}`);
		return element;
	}

	function inputFor(cy: string): HTMLInputElement {
		return getControl<HTMLInputElement>(`input[data-cy="${cy}"], [data-cy="${cy}"] input`);
	}

	async function openEditor() {
		fireEvent.click(getControl('[data-cy="server-download-schedule-toggle"]'));
		await waitFor(() => expect(container.querySelector('[data-cy="server-download-schedule-editor"]')).not.toBeNull());
	}

	async function clickSave() {
		const button = getControl<HTMLButtonElement>('[data-cy="server-download-schedule-save"]');
		fireEvent.click(button);
		await nextTick();
		return button;
	}

	async function selectTimeZone(filter: string, optionName: string) {
		const input = inputFor('server-download-schedule-timezone');
		input.focus();
		fireEvent.input(input, { target: { value: filter } });
		const option = await waitFor(() => getByRole(document.body, 'option', { name: optionName }));
		fireEvent.click(option);
		await nextTick();
	}

	test('Should fetch location on expansion and save edited multiple windows while busy ignores repeat saves', async () => {
		// Arrange
		const server = generatePlexServers({ config: { seed: 77901, plexServerCount: 1 } })[0]!;
		const locationPath = PlexServerPaths.getPlexServerLocationEndpoint(server.id);
		mock.onGet(locationPath).reply(200, generateResultDTO({ timeZone: 'Europe/Amsterdam' }));
		const saved: ServerDownloadSchedule = {
			enabled: false,
			timeZone: null,
			windows: [
				{ days: [1, 2, 3, 4, 5], fromMinute: 600, untilMinute: 1080 },
				{ days: [6, 7], fromMinute: 1350, untilMinute: 135 },
			],
		};
		await mountEditor(server, saved);
		expect(mock.history.get).toEqual([]);
		expect(container.querySelector('[data-cy="server-download-schedule-editor"]')).toBeNull();

		// Act: opening the expansion requests the detected location once.
		await openEditor();
		await waitFor(() => expect(getControl('[data-cy="server-download-schedule-detected-timezone"]').textContent).toContain('Europe/Amsterdam'));
		expect(mock.history.get.map((request) => request.url)).toEqual([locationPath]);

		const pending = new Subject<boolean>();
		const save = vi.spyOn(store, 'saveServerDownloadSchedule').mockReturnValue(pending.asObservable());
		fireEvent.click(getControl('[data-cy="server-download-schedule-enabled"]'));
		await nextTick();
		fireEvent.input(inputFor('server-download-schedule-window-0-from'), { target: { value: '23:30' } });
		fireEvent.input(inputFor('server-download-schedule-window-0-until'), { target: { value: '24:00' } });
		await nextTick();
		await selectTimeZone('Tokyo', 'Asia/Tokyo');

		const saveButton = await clickSave();

		// Assert: edited local draft is sent as a canonical request value.
		expect(save).toHaveBeenCalledExactlyOnceWith(server.machineIdentifier, {
			enabled: true,
			timeZone: 'Asia/Tokyo',
			windows: [
				{ days: [1, 2, 3, 4, 5], fromMinute: 1410, untilMinute: 1440 },
				{ days: [6, 7], fromMinute: 1350, untilMinute: 135 },
			],
		});
		expect(saveButton.disabled).toBe(true);
		await clickSave();
		expect(save).toHaveBeenCalledTimes(1);
		expect(store.getServerSettings(server.machineIdentifier)?.downloadSchedule).toEqual(saved);
		pending.next(true);
		pending.complete();
		await waitFor(() => expect(container.querySelector('[data-cy="server-download-schedule-saved"]')).not.toBeNull());
		expect(saveButton.disabled).toBe(false);
	});

	test('Should retain windows when disabling and recover after a failed save', async () => {
		// Arrange
		const server = generatePlexServers({ config: { seed: 77902, plexServerCount: 1 } })[0]!;
		mock.onGet(PlexServerPaths.getPlexServerLocationEndpoint(server.id)).reply(200, generateResultDTO({ timeZone: 'Europe/Amsterdam' }));
		const saved: ServerDownloadSchedule = {
			enabled: true,
			timeZone: null,
			windows: [{ days: [2, 4], fromMinute: 1320, untilMinute: 360 }],
		};
		await mountEditor(server, saved);
		await openEditor();
		await waitFor(() => expect(getControl('[data-cy="server-download-schedule-detected-timezone"]').textContent).toContain('Europe/Amsterdam'));
		const save = vi.spyOn(store, 'saveServerDownloadSchedule')
			.mockReturnValueOnce(of(false))
			.mockReturnValueOnce(of(true));

		// Act: disabling keeps the local windows and sends them with the disabled state.
		fireEvent.click(getControl('[data-cy="server-download-schedule-enabled"]'));
		await nextTick();
		expect(inputFor('server-download-schedule-window-0-from').value).toBe('22:00');
		expect(inputFor('server-download-schedule-window-0-until').value).toBe('06:00');
		const saveButton = await clickSave();

		// Assert: failure keeps the draft and draft values for retry.
		await waitFor(() => expect(container.querySelector('[data-cy="server-download-schedule-save-error"]')).not.toBeNull());
		expect(save).toHaveBeenCalledExactlyOnceWith(server.machineIdentifier, {
			enabled: false,
			timeZone: null,
			windows: [{ days: [2, 4], fromMinute: 1320, untilMinute: 360 }],
		});
		expect(saveButton.disabled).toBe(false);
		expect(inputFor('server-download-schedule-window-0-until').value).toBe('06:00');

		// Act: retry succeeds and clears the failure.
		await clickSave();
		await waitFor(() => expect(container.querySelector('[data-cy="server-download-schedule-saved"]')).not.toBeNull());
		expect(save).toHaveBeenCalledTimes(2);
		expect(container.querySelector('[data-cy="server-download-schedule-save-error"]')).toBeNull();
	});

	test('Should validate opt-in windows and timezone override, manage windows and send 24:00 end', async () => {
		// Arrange: location detection fails, so an override is required before enabling.
		const server = generatePlexServers({ config: { seed: 77903, plexServerCount: 1 } })[0]!;
		mock.onGet(PlexServerPaths.getPlexServerLocationEndpoint(server.id)).reply(200, generateFailedResultDTO());
		await mountEditor(server, null);
		const save = vi.spyOn(store, 'saveServerDownloadSchedule').mockReturnValue(of(true));
		await openEditor();
		await waitFor(() => expect(getControl('[data-cy="server-download-schedule-detected-timezone"]').textContent).toContain('unavailable'));
		expect(getControl<HTMLButtonElement>('[data-cy="server-download-schedule-timezone-auto"]').disabled).toBe(true);

		// Act: enabling with no windows is blocked.
		fireEvent.click(getControl('[data-cy="server-download-schedule-enabled"]'));
		await nextTick();
		await clickSave();
		expect(save).not.toHaveBeenCalled();
		expect(getControl('[data-cy="server-download-schedule-errors"]').textContent).toContain('Add at least one window');

		// Act: add and remove windows, then enter 22:00-24:00.
		fireEvent.click(getControl('[data-cy="server-download-schedule-add-window"]'));
		fireEvent.click(getControl('[data-cy="server-download-schedule-add-window"]'));
		await nextTick();
		expect(container.querySelectorAll('[data-cy^="server-download-schedule-window-"][data-cy$="-remove"]')).toHaveLength(2);
		fireEvent.click(getControl('[data-cy="server-download-schedule-window-1-remove"]'));
		await nextTick();
		expect(container.querySelector('[data-cy="server-download-schedule-window-1"]')).toBeNull();
		fireEvent.input(inputFor('server-download-schedule-window-0-from'), { target: { value: '22:00' } });
		fireEvent.input(inputFor('server-download-schedule-window-0-until'), { target: { value: '24:00' } });
		await nextTick();

		// Assert: missing timezone override blocks saving.
		await clickSave();
		expect(save).not.toHaveBeenCalled();
		expect(getControl('[data-cy="server-download-schedule-errors"]').textContent).toContain('Choose a known time zone override');

		// Act: equal times are invalid even with an override.
		await selectTimeZone('Europe/Amsterdam', 'Europe/Amsterdam');
		fireEvent.input(inputFor('server-download-schedule-window-0-until'), { target: { value: '22:00' } });
		await nextTick();
		await clickSave();
		expect(save).not.toHaveBeenCalled();
		expect(getControl('[data-cy="server-download-schedule-errors"]').textContent).toContain('cannot be equal');

		// Act: valid override and 24:00 end save successfully.
		fireEvent.input(inputFor('server-download-schedule-window-0-until'), { target: { value: '24:00' } });
		await nextTick();
		await clickSave();
		await waitFor(() => expect(save).toHaveBeenCalledExactlyOnceWith(server.machineIdentifier, {
			enabled: true,
			timeZone: 'Europe/Amsterdam',
			windows: [{ days: [1], fromMinute: 1320, untilMinute: 1440 }],
		}));
		await waitFor(() => expect(container.querySelector('[data-cy="server-download-schedule-saved"]')).not.toBeNull());
	});
});
