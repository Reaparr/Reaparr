import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { createPinia, setActivePinia, type Pinia } from 'pinia';
import { mountSuspended } from '@nuxt/test-utils/runtime';
import { flushPromises, type VueWrapper } from '@vue/test-utils';
import { createI18n } from 'vue-i18n';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { generateFailedResultDTO, generatePlexServers, generateResultDTO } from '@mock';
import { PlexServerPaths } from '@api-urls';
import { useServerStore } from '@store';
import ServerDownloadStatus from '@/components/Views/Downloads/ServerDownloadStatus.vue';
import messages from '@/lang/en-US.json';

describe('Server download resume', () => {
	let { mock } = baseVars();
	let pinia: Pinia;
	let wrapper: VueWrapper | undefined;

	beforeAll(() => baseSetup());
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

	test('Should reconcile a committed resume without losing the queue wake-up error', async () => {
		// Arrange
		const store = useServerStore();
		const servers = generatePlexServers({ config: { seed: 47025, plexServerCount: 2 }, partialData: { isDownloadsPausedByUser: true } });
		store.servers = servers;
		const target = servers[0]!;
		const other = servers[1]!;
		const failure = generateFailedResultDTO({ statusCode: 500, errors: [{ message: 'Queue wake-up failed', metadata: {}, reasons: [] }] });
		mock.onPut(PlexServerPaths.resumePlexServerDownloadsEndpoint(target.id)).reply(500, failure);
		mock.onGet(PlexServerPaths.getPlexServerByIdEndpoint(target.id)).reply(200, generateResultDTO({ ...target, isDownloadsPausedByUser: false }));

		// Act
		const result = subscribeSpyTo(store.setServerPaused(target.id, false));
		await result.onComplete();

		// Assert
		expect(result.getFirstValue()).toMatchObject(failure);
		expect(store.getServer(target.id)?.isDownloadsPausedByUser).toBe(false);
		expect(store.getServer(other.id)?.isDownloadsPausedByUser).toBe(true);
	});

	test('Should keep Resume disabled until the server read completes and ignore repeat clicks', async () => {
		// Arrange
		const store = useServerStore();
		const server = generatePlexServers({ config: { seed: 47026, plexServerCount: 1 }, partialData: { isDownloadsPausedByUser: true } })[0]!;
		store.servers = [server];
		const endpoint = PlexServerPaths.resumePlexServerDownloadsEndpoint(server.id);
		const refreshed = generateResultDTO({ ...server, isDownloadsPausedByUser: false });
		const pending = Promise.withResolvers<[number, typeof refreshed]>();
		mock.onPut(endpoint).reply(200, generateResultDTO(null));
		mock.onGet(PlexServerPaths.getPlexServerByIdEndpoint(server.id)).reply(() => pending.promise);
		wrapper = await mountSuspended(ServerDownloadStatus, {
			props: { plexServerId: server.id, isDownloadsPausedByUser: true },
			global: { plugins: [pinia, createI18n({ legacy: false, locale: 'en-US', messages: { 'en-US': messages } })] },
		});
		const button = wrapper.get('button');

		// Act
		await button.trigger('click');
		await vi.waitFor(() => expect(mock.history.get.map((request) => request.url)).toContain(PlexServerPaths.getPlexServerByIdEndpoint(server.id)));
		expect(button.attributes('disabled')).toBeDefined();
		expect(store.getServer(server.id)?.isDownloadsPausedByUser).toBe(true);
		await button.trigger('click');
		pending.resolve([200, refreshed]);
		await flushPromises();

		// Assert
		expect(mock.history.put.map((request) => request.url)).toEqual([endpoint]);
		expect(store.getServer(server.id)?.isDownloadsPausedByUser).toBe(false);
		expect(button.attributes('disabled')).toBeUndefined();
	});
});
