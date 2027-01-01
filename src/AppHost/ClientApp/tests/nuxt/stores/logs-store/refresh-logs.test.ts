import { describe, beforeAll, beforeEach, test, expect, vi } from 'vitest';
import { createPinia, getActivePinia, setActivePinia } from 'pinia';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { createI18n } from 'vue-i18n';
import LiveLogViewer from '@/components/Views/Settings/Logs/LiveLogViewer.vue';
import messages from '@/lang/en-US.json';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { generateResultDTO } from '@mock';
import { DebugPaths } from '@api-urls';
import { useLogsStore, useSignalrStore } from '@store';
import { LogSeverity, type LiveLogEventDTO } from '@dto';

describe('LogsStore.refreshLogs()', () => {
	let { mock } = baseVars();

	beforeAll(() => {
		baseSetup();
	});

	beforeEach(() => {
		mock = getAxiosMock();
		setActivePinia(createPinia());
	});

	test('Should evict the oldest sequence and keep live arrivals once across stale refreshes', async () => {
		const snapshot = Array.from({ length: 10_001 }, (_, sequence) => ({
			sequence, timestamp: '2026-10-18T12:00:00Z', level: LogSeverity.Information, message: 'Repeated',
		}));
		mock.onGet(DebugPaths.getAllLogsEndpoint()).reply(200, generateResultDTO(snapshot));
		const store = useLogsStore();
		const live = useSignalrStore().logEventSubject;
		const wrapper = await mountSuspended(LiveLogViewer, {
			global: {
				plugins: [getActivePinia()!, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })],
			},
		});
		await vi.waitFor(() => expect(store.getLogs[0]?.sequence).toBe(1));
		expect(mock.history.get.filter(({ url }) => url === DebugPaths.getAllLogsEndpoint())).toHaveLength(1);
		await vi.waitFor(() => expect(wrapper.findAll('.live-log-viewer__row').length).toBeGreaterThan(0));
		expect(wrapper.findAll('.live-log-viewer__row').length).toBeLessThan(100);
		const latest = { ...snapshot[0]!, sequence: 10_001, message: 'Latest' };
		live.next(latest);
		expect(store.getLogs[0]?.sequence).toBe(2);
		expect(store.getLogs.at(-1)).toEqual(latest);
		await subscribeSpyTo(store.refreshLogs()).onComplete();
		live.next(latest);
		live.next(snapshot[0]!);
		expect(store.logs.map((entry) => entry.sequence)).toEqual(Array.from({ length: 10_000 }, (_, i) => i + 2));
		store.setSearch('Latest');
		expect(store.getLogs).toEqual([latest]);
		await wrapper.vm.$nextTick();
		expect(wrapper.text()).toContain('Showing 1 of 10000 cached logs. Only the latest 10000 entries');
		expect(store.levelCount(LogSeverity.Information)).toBe(10_000);
		wrapper.unmount();
		live.next(latest);
		expect(store.logs).toEqual([]);
	});
	test('Should ignore initial history response when LiveLogViewer unmounts before it resolves', async () => {
		// Arrange
		let resolveLogs: ((value: [number, ReturnType<typeof generateResultDTO<LiveLogEventDTO[]>>]) => void) | undefined;
		const delayedEntry: LiveLogEventDTO = {
			sequence: 1,
			timestamp: '2026-10-18T12:00:00Z',
			level: LogSeverity.Information,
			message: 'Delayed log entry',
		};
		mock.onGet(DebugPaths.getAllLogsEndpoint()).reply(() => new Promise((resolve) => {
			resolveLogs = resolve;
		}));
		const store = useLogsStore();
		const wrapper = await mountSuspended(LiveLogViewer, {
			global: {
				plugins: [getActivePinia()!, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })],
			},
		});
		await vi.waitFor(() => expect(resolveLogs).toBeDefined());

		// Act
		wrapper.unmount();
		resolveLogs!([200, generateResultDTO([delayedEntry])]);
		await new Promise((resolve) => setTimeout(resolve, 0));

		// Assert
		expect(store.logs).toEqual([]);
	});
	test('Should merge shared event IDs once and retain separate same-text events across repeated snapshots', async () => {
		// Arrange
		const cached: LiveLogEventDTO = {
			sequence: 100,
			timestamp: '2026-10-18T12:00:00Z',
			level: LogSeverity.Information,
			message: 'Library sync started',
		};
		const firstLive: LiveLogEventDTO = { ...cached, sequence: 101, message: 'Library sync finished' };
		const secondLive: LiveLogEventDTO = { ...firstLive, sequence: 102 };
		let snapshot = [cached];
		mock.onGet(DebugPaths.getAllLogsEndpoint()).reply(() => [200, generateResultDTO(snapshot)]);
		const store = useLogsStore();
		const signalrStore = useSignalrStore();
		await subscribeSpyTo(store.setup()).onComplete();
		expect(store.getLogs).toEqual([cached]);
		signalrStore.logEventSubject.next(firstLive);
		signalrStore.logEventSubject.next(secondLive);
		expect(store.getLogs).toEqual([cached, firstLive, secondLive]);
		snapshot = [cached, firstLive];

		// Act
		await subscribeSpyTo(store.refreshLogs()).onComplete();
		await subscribeSpyTo(store.refreshLogs()).onComplete();

		// Assert
		expect(store.getLogs).toEqual([cached, firstLive, secondLive]);
		expect(store.getLogs.map((entry) => entry.sequence)).toEqual([100, 101, 102]);
		expect(mock.history.get.filter((request) => request.url === DebugPaths.getAllLogsEndpoint())).toHaveLength(3);

		// A later snapshot catches up with the event that arrived after the earlier snapshot.
		snapshot = [cached, firstLive, secondLive];
		await subscribeSpyTo(store.refreshLogs()).onComplete();
		expect(store.getLogs).toEqual([cached, firstLive, secondLive]);
		const failure = { ...cached, sequence: 103, level: LogSeverity.Error, exception: 'Retry failed' };
		signalrStore.logEventSubject.next(failure);
		store.setSearch('ReTrY');
		expect(store.getLogs).toEqual([failure]);
		store.setSelectedLevels([LogSeverity.Information]);
		expect(store.getLogs).toEqual([]);
		store.clearSearch();
		store.toggleSortDirection();
		expect(store.getLogs).toEqual([secondLive, firstLive, cached]);
		expect(store.logs).toEqual([cached, firstLive, secondLive, failure]);
	});
});
