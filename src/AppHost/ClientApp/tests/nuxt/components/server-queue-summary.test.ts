import { useNuxtApp } from '#app';
import { h, nextTick, render } from 'vue';
import { afterEach, beforeAll, beforeEach, describe, expect, test } from 'vitest';
import { baseSetup } from '@services-test-base';
import { generateServerDownloadProgress, Seed } from '@mock';
import { DownloadStatus } from '@dto';
import { useDownloadStore } from '@store';
import ServerQueueSummary from '@/components/Views/Downloads/ServerQueueSummary.vue';

describe('ServerQueueSummary', () => {
	const container = document.createElement('div');
	const store = () => useNuxtApp().vueApp.runWithContext(() => useDownloadStore());

	beforeAll(() => baseSetup());
	beforeEach(() => {
		store().$reset();
		document.body.append(container);
	});
	afterEach(() => {
		render(null, container);
		container.remove();
		store().$reset();
	});

	test('Should distinguish unknown, active, stalled and finished Plex transfers without counting disk speed', async () => {
		const server = generateServerDownloadProgress({
			plexServerId: 7, plexLibraryId: 1, config: { seed: 774, movieDownloadTask: 2, tvShowDownloadTask: 0 }, seed: new Seed(774),
		});
		const [movie, moving] = server.downloads;
		moving!.status = DownloadStatus.Moving;
		moving!.downloadSpeed = 100_000_000;
		moving!.dataReceived = 10;
		const downloads = store();
		downloads.updateServerDownloadProgress(server);
		const vnode = h(ServerQueueSummary, { serverId: server.id });
		vnode.appContext = useNuxtApp().vueApp._context;
		render(vnode, container);
		await nextTick();
		expect(container.textContent).toContain('1 GB / 2 GB downloaded');
		expect(container.textContent).toContain('ETA —');

		const compact = h(ServerQueueSummary, { serverId: server.id, compact: true });
		compact.appContext = vnode.appContext;
		render(compact, container);
		await nextTick();
		expect(container.textContent).toContain('1 GB / 2 GB');
		expect(container.textContent).not.toContain('downloaded');
		expect(container.querySelector('[role="img"]')?.getAttribute('aria-label')).toBe('1 GB / 2 GB downloaded');

		const patch = async (sequence: number, dataReceived: number, downloadSpeed: number, status = DownloadStatus.Downloading) => {
			downloads.updateDownloadPatch({
				serverId: server.id, sequence, deletedIds: [],
				upserts: [{ ...movie!, parentId: '', status, dataReceived, downloadSpeed }],
			});
			await nextTick();
		};
		await patch(1, 100_000_000, 10_000_000);
		expect(container.textContent).toContain('ETA ~1m 30s');
		expect(container.textContent).not.toContain('if resumed');
		await patch(2, 400_000_000, 0);
		expect(container.textContent).toContain('ETA ~1m if resumed');
		await patch(3, 999_999_999, 10_000_000);
		expect(container.textContent).toContain('ETA ~1s');
		await patch(4, 1_000_000_000, 0);
		expect(container.textContent).toContain('2 GB / 2 GB');
		expect(container.textContent).toContain('Download complete');
		expect(container.textContent).not.toContain('ETA');
	});
});
