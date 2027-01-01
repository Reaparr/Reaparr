import { describe, beforeAll, beforeEach, test, expect } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { subscribeSpyTo, baseSetup, getAxiosMock, baseVars } from '@services-test-base';
import { generateFailedResultDTO, generateResultDTO } from '@mock';
import { PlexLibraryPaths } from '@api/api-paths';
import { StoreNames, type ISetupResult } from '@interfaces';
import { useLibraryStore } from '@store';

describe('LibraryStore.setup()', () => {
	let { mock } = baseVars();

	beforeAll(() => {
		baseSetup();
	});

	beforeEach(() => {
		mock = getAxiosMock();
		setActivePinia(createPinia());
	});

	test('Should distinguish a failed inventory from an empty library list', async () => {
		mock.onGet(PlexLibraryPaths.getAllPlexLibrariesEndpoint()).reply(200, generateFailedResultDTO());
		mock.onGet(PlexLibraryPaths.getLibrarySyncStatusEndpoint()).reply(200, generateResultDTO([]));
		const result = subscribeSpyTo(useLibraryStore().setup());
		await result.onComplete();
		expect(result.getFirstValue()).toEqual({ name: StoreNames.LibraryStore, isSuccess: false });
	});

	test('Should return success and complete when setup is run', async () => {
		// Arrange
		const libraryStore = useLibraryStore();

		mock.onGet(PlexLibraryPaths.getAllPlexLibrariesEndpoint()).reply(200, generateResultDTO([]));
		const setupResult: ISetupResult = {
			isSuccess: true,
			name: StoreNames.LibraryStore,
		};

		// Act
		const result = subscribeSpyTo(libraryStore.setup());
		await result.onComplete();

		// Assert
		expect(result.getFirstValue()).toEqual(setupResult);
		expect(result.receivedComplete()).toEqual(true);
	});
});
