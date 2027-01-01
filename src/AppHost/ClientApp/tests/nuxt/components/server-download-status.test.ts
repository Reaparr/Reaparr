import { useNuxtApp } from '#app';
import { fireEvent, waitFor } from '@testing-library/dom';
import { h, nextTick, render } from 'vue';
import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { baseSetup, baseVars, getAxiosMock } from '@services-test-base';
import { generateFailedResultDTO, generatePlexServers, generateResultDTO } from '@mock';
import { PlexServerPaths } from '@api-urls';
import { useServerStore } from '@store';
import type * as Composables from '@composables';
import { showErrorNotification } from '@composables';
import ServerDownloadStatus from '@/components/Views/Downloads/ServerDownloadStatus.vue';

vi.mock('@composables', async (importOriginal) => ({
	...await importOriginal<typeof Composables>(),
	showErrorNotification: vi.fn(),
}));

describe('ServerDownloadStatus', () => {
	let container: HTMLElement | undefined;
	let { mock } = baseVars();

	beforeAll(() => baseSetup());
	beforeEach(() => {
		mock = getAxiosMock();
		vi.mocked(showErrorNotification).mockClear();
		useNuxtApp().vueApp.runWithContext(() => useServerStore()).$reset();
	});
	afterEach(() => {
		if (container) {
			render(null, container);
			container.remove();
			container = undefined;
		}
		useNuxtApp().vueApp.runWithContext(() => useServerStore()).$reset();
		mock.restore();
		vi.useRealTimers();
		vi.restoreAllMocks();
	});

	function getControl<T extends Element = HTMLElement>(selector: string): T {
		if (!container) throw new Error('Component is not mounted');
		const element = container.querySelector<T>(selector);
		if (!element) throw new Error(`Missing element: ${selector}`);
		return element;
	}

	test.each([true, false])('Should notify when the server command fails (resuming: %s)', async (resuming) => {
		const server = generatePlexServers({ config: { seed: 77921, plexServerCount: 1 } })[0]!;
		const command = resuming ? PlexServerPaths.resumePlexServerDownloadsEndpoint(server.id) : PlexServerPaths.pausePlexServerDownloadsEndpoint(server.id);
		mock.onPut(command).reply(200, generateFailedResultDTO({ statusCode: 500 }));
		mock.onGet(PlexServerPaths.getPlexServerByIdEndpoint(server.id)).reply(200, generateResultDTO({ ...server, isDownloadsPausedByUser: !resuming }));
		const appContext = useNuxtApp().vueApp._context;
		container = document.createElement('div');
		document.body.append(container);
		const vnode = h(ServerDownloadStatus, { plexServerId: server.id, isDownloadsPausedByUser: resuming });
		vnode.appContext = appContext;
		render(vnode, container);
		await nextTick();

		fireEvent.click(getControl('button'));
		await waitFor(() => expect(showErrorNotification).toHaveBeenCalledWith(
			expect.stringContaining(resuming ? 'Could not confirm that downloads resumed' : 'Could not confirm that downloads paused'),
			5000,
		));
	});

	test('Should distinguish a failed status refresh from a failed resume', async () => {
		const server = generatePlexServers({ config: { seed: 77922, plexServerCount: 1 } })[0]!;
		mock.onPut(PlexServerPaths.resumePlexServerDownloadsEndpoint(server.id)).reply(200, generateResultDTO(null));
		mock.onGet(PlexServerPaths.getPlexServerByIdEndpoint(server.id)).reply(503, generateFailedResultDTO({ statusCode: 503 }));
		container = document.createElement('div');
		document.body.append(container);
		const vnode = h(ServerDownloadStatus, { plexServerId: server.id, isDownloadsPausedByUser: true });
		vnode.appContext = useNuxtApp().vueApp._context;
		render(vnode, container);
		await nextTick();

		const button = getControl<HTMLButtonElement>('button');
		fireEvent.click(button);
		await waitFor(() => expect(showErrorNotification).toHaveBeenCalledWith(
			expect.stringContaining('server status could not be refreshed'),
			5000,
		));
		expect(button.disabled).toBe(false);
	});

	test('Should show no scheduled start for a fully paused week', async () => {
		container = document.createElement('div');
		document.body.append(container);
		const vnode = h(ServerDownloadStatus, {
			plexServerId: 1,
			isDownloadsPausedByUser: false,
			downloadScheduleStatus: { isAllowed: false, isCustom: false, usesFallbackTimeZone: false, timeZone: 'UTC', nextChangeAt: null },
		});
		vnode.appContext = useNuxtApp().vueApp._context;
		render(vnode, container);
		await nextTick();
		expect(container.textContent).not.toContain('No upcoming start');
		expect(getControl('[data-cy="server-download-status-outside-window"]').getAttribute('aria-description')).toContain('No upcoming start');
		expect(getControl('[data-cy="server-download-status-toggle"]').textContent).toContain('Pause manually');
	});

	test.each([true, false])('Shows the scheduled rate and distinguishes a shared budget (custom: %s)', async (isCustom) => {
		container = document.createElement('div');
		document.body.append(container);
		const onEditSchedule = vi.fn();
		const onHeaderClick = vi.fn();
		container.addEventListener('click', onHeaderClick);
		const update = async (limitKb: number | null, paused = false, nextChangeAt: string | null = '2026-12-30T01:00:00Z') => {
			const vnode = h(ServerDownloadStatus, {
				plexServerId: 1, isDownloadsPausedByUser: paused, onEditSchedule,
				downloadScheduleStatus: { isAllowed: true, isCustom, usesFallbackTimeZone: false, timeZone: 'UTC', limitKb, nextChangeAt },
			});
			vnode.appContext = useNuxtApp().vueApp._context;
			render(vnode, container!);
			await nextTick();
		};
		await update(2048);
		const chip = getControl('[data-cy="server-download-status-speed-limited"]');
		expect(chip.textContent?.trim()).toBe(isCustom ? 'Speed limited: 2 MB/s' : 'Speed limited: 2 MB/s shared');
		expect(chip.getAttribute('aria-description')).toContain(isCustom ? 'Server schedule' : 'Global download schedule');
		expect(chip.getAttribute('aria-description')).toContain('Configured limit: 2,048 kB/s');
		expect(chip.getAttribute('aria-description')).toContain('Next change:');
		expect(container.textContent).not.toContain('Until');
		const discovered = vi.spyOn(useNuxtApp().$telemetry, 'downloadScheduleChipDiscovered');
		fireEvent.click(chip);
		expect(discovered).toHaveBeenCalledExactlyOnceWith(isCustom ? 'server' : 'global');
		expect(onEditSchedule).toHaveBeenCalledExactlyOnceWith(isCustom);
		expect(onHeaderClick).not.toHaveBeenCalled();
		await update(1536, false, '2026-12-29T23:00:00Z');
		expect(chip.textContent).toContain('1.5 MB/s');
		expect(chip.getAttribute('aria-description')).toContain('11:00 PM');
		await update(566, false, null);
		expect(chip.textContent).toContain('566 kB/s');
		expect(chip.getAttribute('aria-description')).not.toContain('Next change:');
		await update(2048, true);
		expect(container.textContent).toContain('Paused manually');
		expect(container.textContent).not.toContain('Speed limited');
		await update(null);
		expect(container.textContent).not.toContain('Speed limited');
		expect(container.textContent).not.toContain('kB/s');
	});

	test('Should show mixed pause reasons and server-local next start, then resume with busy protection', async () => {
		// Arrange
		const server = generatePlexServers({ config: { seed: 77920, plexServerCount: 1 } })[0]!;
		const pending = Promise.withResolvers<[number, unknown]>();
		mock.onPut(PlexServerPaths.resumePlexServerDownloadsEndpoint(server.id)).reply(() => pending.promise);
		mock.onGet(PlexServerPaths.getPlexServerByIdEndpoint(server.id)).reply(200, generateResultDTO(server));
		const appContext = useNuxtApp().vueApp._context;
		container = document.createElement('div');
		document.body.append(container);
		const vnode = h(ServerDownloadStatus, {
			plexServerId: server.id,
			isDownloadsPausedByUser: true,
			downloadScheduleStatus: {
				timeZone: 'America/New_York',
				isCustom: true,
				usesFallbackTimeZone: false,
				isAllowed: false,
				nextChangeAt: '2026-12-27T07:30:00.000Z',
			},
		});
		vnode.appContext = appContext;
		render(vnode, container);
		await nextTick();

		// Assert: both holds are reported and the next start uses the server time zone, not the browser time zone.
		expect(getControl('[data-cy="server-download-status-paused-manually"]').textContent).toContain('Paused manually');
		expect(getControl('[data-cy="server-download-status-outside-window"]').textContent).toContain(
			'Paused by schedule',
		);
		const details = getControl('[data-cy="server-download-status-outside-window"]').getAttribute('aria-description');
		expect(details).toContain('America/New_York');
		expect(details).toContain('2:30');
		expect(container.textContent).not.toContain('2:30');
		const button = getControl<HTMLButtonElement>(`[data-cy="resume-server-${server.id}"]`);
		expect(button.textContent).toContain('Resume');

		// Act: resume once, then ignore repeat clicks while the request is pending.
		fireEvent.click(button);
		await nextTick();
		expect(button.disabled).toBe(true);
		fireEvent.click(button);
		await nextTick();
		expect(mock.history.put.map((request) => request.url)).toEqual([
			PlexServerPaths.resumePlexServerDownloadsEndpoint(server.id),
		]);
		pending.resolve([200, generateResultDTO({})]);
		await waitFor(() => expect(button.disabled).toBe(false));
		expect(mock.history.get.map((request) => request.url)).toContain(
			PlexServerPaths.getPlexServerByIdEndpoint(server.id),
		);
	});
});
