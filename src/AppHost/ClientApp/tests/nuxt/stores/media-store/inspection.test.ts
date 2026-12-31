import { beforeAll, beforeEach, describe, expect, test } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { firstValueFrom } from 'rxjs';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { generatePlexMedia, generateResultDTO } from '@mock';
import { useMediaStore } from '@store';
import { type PlexMediaFileInfoBatchItemDTO, PlexMediaType } from '@dto';
import type { ResultDTO } from '@interfaces';

describe('MediaStore - title and file inspection', () => {
	let { mock } = baseVars();
	beforeAll(() => baseSetup());
	beforeEach(() => {
		mock = getAxiosMock();
		setActivePinia(createPinia());
	});

	test('Should distinguish series enrichment from episode file inspection for the same ID', async () => {
		// Arrange
		const title = { network: 'Test network', links: [] };
		const files = [{ plexApiMediaId: 31, plexApiPartId: 17, partIndex: 0, streams: [] }];
		mock.onGet('/api/PlexMedia/enrichment/7').reply(200, generateResultDTO(title));
		mock.onGet('/api/PlexMedia/file-info/7').reply(200, generateResultDTO(files));
		const store = useMediaStore();

		// Act
		const result = subscribeSpyTo(store.getMediaEnrichment(7, PlexMediaType.TvShow));
		await result.onComplete();
		expect(mock.history.get).toHaveLength(1);
		const inspection = subscribeSpyTo(store.getMediaFileInfo(7, PlexMediaType.Episode));
		await inspection.onComplete();

		// Assert
		expect(result.getValues()).toEqual([title]);
		expect(inspection.getValues()).toEqual([files]);
		expect(mock.history.get.map((r) => [r.url, r.params, r.handleErrorsLocally])).toEqual([
			['/api/PlexMedia/enrichment/7', { type: PlexMediaType.TvShow }, true],
			['/api/PlexMedia/file-info/7', { type: PlexMediaType.Episode }, true],
		]);
	});

	const batchUrl = '/api/PlexMedia/file-info/batch';
	const tv = { root: PlexMediaType.TvShow, group: PlexMediaType.Season, playable: PlexMediaType.Episode };
	const music = { root: PlexMediaType.MusicArtist, group: PlexMediaType.MusicAlbum, playable: PlexMediaType.MusicTrack };
	function collection(count: number, types = tv) {
		const base = generatePlexMedia({ config: { seed: 803 }, partialData: { type: types.playable, plexServerId: 2, plexLibraryId: 4, children: [] } });
		const items = Array.from({ length: count }, (_, i) => ({ ...base, id: i + 1, mediaData: [{ ...base.mediaData[0]!, id: i + 1 }] }));
		const groups = Array.from({ length: Math.ceil(count / 10) }, (_, i) => ({
			...base, id: i + 1, type: types.group, children: items.slice(i * 10, i * 10 + 10), mediaData: [],
		}));
		return { ...base, id: 803, type: types.root, children: groups, mediaData: [] };
	}

	function fileInfo(mediaId: number): PlexMediaFileInfoBatchItemDTO {
		return { mediaId, files: [{ plexApiMediaId: mediaId + 100, plexApiPartId: mediaId + 200, partIndex: 0, streams: [] }] };
	}

	test.each([tv, music])('Should preload $root in four batches and share active, prioritized and completed requests', async (types) => {
		// Arrange
		const store = useMediaStore();
		const pending = Promise.withResolvers<[number, ResultDTO<PlexMediaFileInfoBatchItemDTO[]>]>();
		const lastBackgroundBatch = Promise.withResolvers<undefined>();
		const ids = (start: number) => Array.from({ length: 25 }, (_, i) => start + i);
		mock.onPost(batchUrl).reply((config) => {
			const { mediaIds }: { mediaIds: number[] } = JSON.parse(config.data);
			if (mediaIds[0] === 1) return pending.promise;
			if (mediaIds[0] === 51) lastBackgroundBatch.resolve(undefined);
			return [200, generateResultDTO(mediaIds.map(fileInfo).reverse())];
		});
		mock.onGet('/api/PlexMedia/file-info/95').reply(200, generateResultDTO(fileInfo(95).files));
		const request = (start: number) => ({ rootType: types.root, rootId: 803, mediaIds: ids(start) });
		const inspect = (id: number) => firstValueFrom(store.getMediaFileInfo(id, types.playable));

		// Act
		const stop = store.preloadMediaFileInfo(collection(100, types));
		const first = inspect(1);
		await expect(inspect(95)).resolves.toEqual(fileInfo(95).files);
		expect(mock.history.post.map((r) => JSON.parse(r.data))).toEqual([1, 76].map(request));
		pending.resolve([200, generateResultDTO(ids(1).reverse().map(fileInfo))]);
		await expect(first).resolves.toEqual(fileInfo(1).files);
		await lastBackgroundBatch.promise;
		await expect(inspect(75)).resolves.toEqual(fileInfo(75).files);

		// Assert
		await expect(inspect(25)).resolves.toEqual(fileInfo(25).files);
		expect(mock.history.post.map((r) => JSON.parse(r.data))).toEqual([1, 76, 26, 51].map(request));
		expect(mock.history.get).toHaveLength(0);
		stop?.();
		await inspect(95);
		expect(mock.history.get.map((r) => [r.url, r.params])).toEqual([['/api/PlexMedia/file-info/95', { type: types.playable }]]);
	});

	test('Should continue after a failed batch and cancel active and queued batches on reset', async () => {
		// Arrange
		const store = useMediaStore();
		const started = Promise.withResolvers<undefined>();
		const pending = Promise.withResolvers<[number, ResultDTO<PlexMediaFileInfoBatchItemDTO[]>]>();
		mock.onPost(batchUrl).replyOnce(200, { ...generateResultDTO([]), isSuccess: false });
		mock.onPost(batchUrl).reply(() => {
			started.resolve(undefined);
			return pending.promise;
		});

		// Act
		store.preloadMediaFileInfo(collection(51, music));
		await started.promise;
		store.$reset();
		pending.resolve([200, generateResultDTO([])]);

		// Assert
		expect(mock.history.post.map((r) => JSON.parse(r.data).mediaIds[0])).toEqual([1, 26]);
		expect(mock.history.post[1]!.signal?.aborted).toBe(true);
	});

	test('Should isolate missing episodes and skip duplicate, foreign and fileless rows in a partial batch', async () => {
		// Arrange
		const store = useMediaStore();
		const show = collection(26);
		const season = show.children[0]!;
		const episode = season.children[0]!;
		season.children.push(episode, { ...episode, id: 27, mediaData: [] }, { ...episode, id: 28, plexLibraryId: show.plexLibraryId + 1 });
		mock.onPost(batchUrl).replyOnce(200, generateResultDTO([fileInfo(2)]));
		mock.onPost(batchUrl).replyOnce(200, generateResultDTO([fileInfo(26)]));
		mock.onGet('/api/PlexMedia/file-info/1').reply(200, generateResultDTO(fileInfo(1).files));

		// Act
		store.preloadMediaFileInfo(show);
		await expect(firstValueFrom(store.getMediaFileInfo(2, PlexMediaType.Episode))).resolves.toEqual(fileInfo(2).files);
		await expect(firstValueFrom(store.getMediaFileInfo(26, PlexMediaType.Episode))).resolves.toEqual(fileInfo(26).files);
		await expect(firstValueFrom(store.getMediaFileInfo(1, PlexMediaType.Episode))).resolves.toEqual(fileInfo(1).files);

		// Assert
		expect(mock.history.post.map((r) => JSON.parse(r.data).mediaIds)).toEqual([Array.from({ length: 25 }, (_, i) => i + 1), [26]]);
		expect(mock.history.get.map((r) => r.url)).toEqual(['/api/PlexMedia/file-info/1']);
	});

	test('Should reject an unsuccessful file response rather than reporting empty tracks', async () => {
		// Arrange
		mock.onGet('/api/PlexMedia/file-info/31').reply(200, { ...generateResultDTO([]), isSuccess: false });

		// Act
		const response = firstValueFrom(useMediaStore().getMediaFileInfo(31, PlexMediaType.MusicTrack));

		// Assert
		await expect(response).rejects.toThrow();
		expect(mock.history.get).toHaveLength(1);
	});
});
