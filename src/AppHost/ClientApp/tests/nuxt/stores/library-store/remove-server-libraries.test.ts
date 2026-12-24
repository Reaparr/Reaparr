import { beforeAll, beforeEach, describe, expect, test } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { baseSetup } from '@services-test-base';
import type { LibrarySyncJobQueueDTO, LibrarySyncProgressDTO, PlexLibraryDTO } from '@dto';
import { useLibraryStore } from '@store';

function makeLibrary(id: number, plexServerId: number): PlexLibraryDTO {
	return { id, plexServerId, title: `lib-${id}` } as PlexLibraryDTO;
}

describe('LibraryStore.removeServerLibraries()', () => {
	beforeAll(() => {
		baseSetup();
	});

	beforeEach(() => {
		setActivePinia(createPinia());
	});

	test('Should evict only the target server libraries and their sync state', () => {
		const store = useLibraryStore();
		store.libraries = [makeLibrary(11, 1), makeLibrary(12, 1), makeLibrary(21, 2)];
		store.syncQueues = [
			{ plexLibraryId: 11, plexServerId: 1 } as LibrarySyncJobQueueDTO,
			{ plexLibraryId: 12, plexServerId: 1 } as LibrarySyncJobQueueDTO,
			{ plexLibraryId: 21, plexServerId: 2 } as LibrarySyncJobQueueDTO,
		];
		store.progress = [
			{ plexLibraryId: 11 } as LibrarySyncProgressDTO,
			{ plexLibraryId: 21 } as LibrarySyncProgressDTO,
		];

		store.removeServerLibraries(1);

		expect(store.libraries).toEqual([makeLibrary(21, 2)]);
		expect(store.syncQueues).toEqual([{ plexLibraryId: 21, plexServerId: 2 }]);
		expect(store.progress).toEqual([{ plexLibraryId: 21 }]);
	});

	test('Should be a no-op when the server has no libraries', () => {
		const store = useLibraryStore();
		store.libraries = [makeLibrary(21, 2)];
		store.removeServerLibraries(1);
		expect(store.libraries).toEqual([makeLibrary(21, 2)]);
	});
});
