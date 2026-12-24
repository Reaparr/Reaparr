import { beforeAll, beforeEach, describe, expect, test } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { baseSetup } from '@services-test-base';
import type { PlexServerConnectionDTO } from '@dto';
import { useServerConnectionStore } from '@store';

function makeConnection(id: number, plexServerId: number): PlexServerConnectionDTO {
	return { id, plexServerId } as PlexServerConnectionDTO;
}

describe('ServerConnectionStore.removeServerConnections()', () => {
	beforeAll(() => {
		baseSetup();
	});

	beforeEach(() => {
		setActivePinia(createPinia());
	});

	test('Should evict only the target server connections and their loading flags', () => {
		const store = useServerConnectionStore();
		store.serverConnections = [
			makeConnection(101, 1),
			makeConnection(102, 1),
			makeConnection(201, 2),
		];
		store.connectionLoadingById = { 101: true, 102: true, 201: true };

		store.removeServerConnections(1);

		expect(store.serverConnections).toEqual([makeConnection(201, 2)]);
		expect(store.connectionLoadingById).toEqual({ 201: true });
	});

	test('Should be a no-op when the server has no connections', () => {
		const store = useServerConnectionStore();
		store.serverConnections = [makeConnection(201, 2)];
		store.removeServerConnections(1);
		expect(store.serverConnections).toEqual([makeConnection(201, 2)]);
	});
});
