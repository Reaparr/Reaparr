import { afterEach, beforeEach, describe, expect, test, vi } from 'vitest';
import { mockNuxtImport } from '@nuxt/test-utils/runtime';
import chunkRecoveryPlugin from '@/plugins/chunk-recovery.client';

type HookCallback = () => void;

const routerState = vi.hoisted(() => ({
	beforeEach: null as null | HookCallback,
	afterEach: null as null | HookCallback,
	onError: null as null | HookCallback,
}));

const routerMocks = vi.hoisted(() => ({
	beforeEach: vi.fn((callback: HookCallback) => {
		routerState.beforeEach = callback;
	}),
	afterEach: vi.fn((callback: HookCallback) => {
		routerState.afterEach = callback;
	}),
	onError: vi.fn((callback: HookCallback) => {
		routerState.onError = callback;
	}),
}));

const buildId = 'build-id-123';
const baseURL = '/reaparr/';
const storageKey = `reaparr:chunk-recovery:${baseURL}`;

const reloadMock = vi.hoisted(() => vi.fn());

mockNuxtImport('useRouter', () => () => routerMocks);
mockNuxtImport('useRuntimeConfig', () => () => ({ app: { buildId, baseURL } }));

function createStorage(): Storage {
	const values = new Map<string, string>();
	return {
		getItem: (key: string) => values.get(key) ?? null,
		setItem: (key: string, value: string) => {
			values.set(key, String(value));
		},
		removeItem: (key: string) => {
			values.delete(key);
		},
		clear: () => values.clear(),
		key: (index: number) => [...values.keys()][index] ?? null,
		get length() {
			return values.size;
		},
	} as unknown as Storage;
}

type PluginApp = {
	hook: (name: string, callback: HookCallback) => void;
};

function runPlugin(): Map<string, HookCallback> {
	const hooks = new Map<string, HookCallback>();
	const app: PluginApp = {
		hook(name, callback) {
			hooks.set(name, callback);
		},
	};
	const plugin = chunkRecoveryPlugin as unknown as
		| ((nuxtApp: PluginApp) => void)
		| { setup: (nuxtApp: PluginApp) => void };
	if (typeof plugin === 'function') {
		plugin(app);
	} else {
		plugin.setup(app);
	}
	return hooks;
}

function setOnline(online: boolean): void {
	Object.defineProperty(window.navigator, 'onLine', { configurable: true, value: online });
}

describe('Chunk recovery plugin', () => {
	let hooks: Map<string, HookCallback>;

	beforeEach(() => {
		hooks = runPlugin();
		setOnline(true);
		vi.stubGlobal('sessionStorage', createStorage());
		Object.defineProperty(window.location, 'reload', { configurable: true, value: reloadMock });
	});

	afterEach(() => {
		reloadMock.mockClear();
		routerState.beforeEach = null;
		routerState.afterEach = null;
		routerState.onError = null;
		delete (window.navigator as unknown as Record<string, unknown>).onLine;
		delete (window.location as unknown as Record<string, unknown>).reload;
		vi.unstubAllGlobals();
	});

	const onChunkError = () => {
		const callback = hooks.get('app:chunkError');
		expect(callback).toBeTypeOf('function');
		callback!();
	};

	test('Should reload once for the first chunk error of a build', () => {
		onChunkError();
		expect(reloadMock).toHaveBeenCalledTimes(1);
		expect(sessionStorage.getItem(storageKey)).toBe(buildId);
	});

	test('Should not reload again for a second chunk error in the same build', () => {
		onChunkError();
		onChunkError();
		expect(reloadMock).toHaveBeenCalledTimes(1);
	});

	test('Should reload again when the stored build id is stale', () => {
		sessionStorage.setItem(storageKey, 'previous-build-id');
		onChunkError();
		expect(reloadMock).toHaveBeenCalledTimes(1);
		expect(sessionStorage.getItem(storageKey)).toBe(buildId);
	});

	test('Should not reload while a navigation is in progress', () => {
		routerState.beforeEach!();
		onChunkError();
		expect(reloadMock).not.toHaveBeenCalled();
		expect(sessionStorage.getItem(storageKey)).toBeNull();
	});

	test('Should reload again after the navigation guard is released', () => {
		routerState.beforeEach!();
		onChunkError();
		routerState.afterEach!();
		onChunkError();
		expect(reloadMock).toHaveBeenCalledTimes(1);
	});

	test('Should reload again after a router error clears the navigation state', () => {
		routerState.beforeEach!();
		onChunkError();
		routerState.onError!();
		onChunkError();
		expect(reloadMock).toHaveBeenCalledTimes(1);
	});

	test('Should not reload while offline', () => {
		setOnline(false);
		onChunkError();
		expect(reloadMock).not.toHaveBeenCalled();
		expect(sessionStorage.getItem(storageKey)).toBeNull();
	});

	test('Should not reload when reading session storage throws', () => {
		vi.stubGlobal('sessionStorage', {
			...createStorage(),
			getItem: vi.fn(() => {
				throw new Error('storage unavailable');
			}),
		} as unknown as Storage);
		expect(() => onChunkError()).not.toThrow();
		expect(reloadMock).not.toHaveBeenCalled();
	});

	test('Should not reload when writing session storage throws', () => {
		vi.stubGlobal('sessionStorage', {
			...createStorage(),
			setItem: vi.fn(() => {
				throw new Error('storage unavailable');
			}),
		} as unknown as Storage);
		expect(() => onChunkError()).not.toThrow();
		expect(reloadMock).not.toHaveBeenCalled();
	});
});
