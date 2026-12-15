import { describe, beforeAll, beforeEach, test, expect } from 'vitest';
import { createPinia, setActivePinia } from 'pinia';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { PlexServerConnectionPaths, PlexServerPaths } from '@api/api-paths';
import { generatePlexServers, generateResultDTO } from '@mock';
import { useServerStore, useSettingsStore } from '@store';

describe('ServerStore.getServers()', () => {
	let { mock, config } = baseVars();

	beforeAll(() => {
		baseSetup();
	});

	beforeEach(() => {
		mock = getAxiosMock();
		setActivePinia(createPinia());
	});

	test('Should return a server by Id when given a serverId', async () => {
		// Arrange
		config = {
			seed: 1536,
			plexServerCount: 3,
		};
		const serverStore = useServerStore();
		const servers = generatePlexServers({ config });
		mock.onGet(PlexServerPaths.getAllPlexServersEndpoint()).reply(200, generateResultDTO(servers));
		mock.onGet(PlexServerConnectionPaths.getAllPlexServerConnectionsEndpoint()).reply(200, generateResultDTO([]));

		// Act
		await subscribeSpyTo(serverStore.setup()).onComplete();
		const serverResult = serverStore.getServer(servers[2]!.id);

		// Assert
		expect(serverResult).not.toBeNaN();
		expect(serverResult?.id).toEqual(servers[2]!.id);
		expect(serverResult).toEqual(servers[2]);
	});

	test('Should resolve custom server name, live server name, unknown fallback, and privacy modes in getServerName', async () => {
		// Arrange
		config = { seed: 1537, plexServerCount: 1 };
		const serverStore = useServerStore();
		const settingsStore = useSettingsStore();
		const servers = generatePlexServers({ config });
		const server = servers[0]!;
		server.name = 'Renamed Live Server';
		mock.onGet(PlexServerPaths.getAllPlexServersEndpoint()).reply(200, generateResultDTO(servers));
		mock.onGet(PlexServerConnectionPaths.getAllPlexServerConnectionsEndpoint()).reply(200, generateResultDTO([]));
		await subscribeSpyTo(serverStore.setup()).onComplete();

		// Act & Assert
		expect(serverStore.getServerName(server.id)).toBe('Renamed Live Server');
		expect(serverStore.getServerName(999)).toBe('**UNKNOWN**');

		settingsStore.serverSettings.data = [{
			machineIdentifier: server.machineIdentifier,
			plexServerName: 'Custom Home NAS',
			downloadSpeedLimit: 0,
			allowStreamDownloader: false,
		}];
		expect(serverStore.getServerName(server.id)).toBe('Custom Home NAS');

		settingsStore.setNameMode('server', 'masked');
		expect(serverStore.getServerName(server.id)).toBe('**MASKED**');

		settingsStore.setNameMode('server', 'alias');
		expect(serverStore.getServerName(server.id)).toBe(settingsStore.displayName('server', server.id, ''));
	});
});
