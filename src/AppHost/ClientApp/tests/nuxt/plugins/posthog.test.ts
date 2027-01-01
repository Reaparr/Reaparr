import { afterEach, beforeAll, beforeEach, describe, expect, test, vi } from 'vitest';
import { flushPromises } from '@vue/test-utils';
import { ref } from 'vue';
import { createPinia, setActivePinia } from 'pinia';
import { createMemoryHistory, createRouter, type Router } from 'vue-router';
import type { CaptureResult, CapturedNetworkRequest, PostHogConfig } from 'posthog-js';
import { mockNuxtImport } from '@nuxt/test-utils/runtime';

import { type BrowserTelemetryBootstrapDTO, IntegrationType, PlexMediaType } from '@dto';
import { useAuthenticationStore, useGlobalStore, useIntegrationStore, useLibraryStore, useServerStore, useSettingsStore } from '@store';
import { baseSetup, baseVars, getAxiosMock, subscribeSpyTo } from '@services-test-base';
import { generateFailedResultDTO, generatePlexLibrary, generatePlexServer, generateResultDTO, generateSettingsModel, Seed } from '@mock';
import { SettingsPaths, TelemetryPaths } from '@api-urls';
import posthogPlugin, {
	maskReplayAttribute,
	maskReplayNetworkRequest,
	sanitizeCapture,
	redactUrlCredentials,
} from '@/plugins/2.posthog.client';
import type { ITelemetry } from '@composables/telemetry/ITelemetry';

const posthogMock = vi.hoisted(() => {
	const client = {
		__loaded: false,
		init: vi.fn<(key: string, config: Partial<PostHogConfig>) => void>(),
		get_distinct_id: vi.fn<() => string>(),
		identify: vi.fn<(id: string, properties?: Record<string, unknown>) => void>(),
		setPersonProperties: vi.fn(),
		capture: vi.fn(),
		captureException: vi.fn(),
		opt_in_capturing: vi.fn(),
		opt_out_capturing: vi.fn(),
		register: vi.fn(),
		reset: vi.fn(),
		unregister: vi.fn(),
		set_config: vi.fn<(config: Partial<PostHogConfig>) => void>(),
		startExceptionAutocapture: vi.fn(),
		stopExceptionAutocapture: vi.fn(),
		startSessionRecording: vi.fn(),
		stopSessionRecording: vi.fn(),
	};
	const config = { publicKey: 'phc_test', host: '/e', uiHost: 'https://ui.example.test' };
	return { client, config, provide: vi.fn<(name: string, telemetry: ITelemetry) => void>() };
});
vi.mock('posthog-js', () => ({ default: posthogMock.client }));
mockNuxtImport('useRuntimeConfig', () => () => ({ public: { posthog: posthogMock.config } }));

type PluginHook = (error: Error, ...args: unknown[]) => void;

type PluginApp = {
	$router: Router;
	hook: (name: string, callback: PluginHook) => void;
	provide: (name: string, telemetry: ITelemetry) => void;
};
const bootstrap: BrowserTelemetryBootstrapDTO = {
	apiHost: 'https://telemetry.example.test',
	projectToken: 'phc_test',
	distinctId: '5e2c5c48-aa0f-4f21-8c65-94e72b2bd389',
	releaseVersion: '0.41.0-dev.1',
	buildDate: '2026-11-29T12:34:56Z',
	releaseChannel: 'dev',
	runtimeEnvironment: 'Production',
	runtimeMode: 'docker',
	runtimeIdentifier: 'linux-x64',
	platform: 'Linux',
};

const privacyRouter = createRouter({
	history: createMemoryHistory('/reaparr'),
	routes: [
		{ path: '/', component: {} },
		{ path: '/login', component: {} },
		{ path: '/movies/:libraryId/details/:movieId', component: {} },
		{ path: '/settings/advanced', component: {} },
	],
});

function runPlugin(router: Router, hooks: Map<string, PluginHook>): void {
	const app: PluginApp = {
		$router: { ...router, afterEach: (callback) => router.afterEach(callback) ?? vi.fn() },
		provide: posthogMock.provide,
		hook(name, callback) {
			hooks.set(name, callback);
		},
	};
	const plugin = posthogPlugin as unknown as ((nuxtApp: PluginApp) => void) | { setup: (nuxtApp: PluginApp) => void };
	if (typeof plugin === 'function') {
		plugin(app);
	} else {
		plugin.setup(app);
	}
}

describe('PostHog browser plugin', () => {
	let { appConfig, mock } = baseVars();
	const { config } = baseVars();

	beforeAll(() => {
		({ appConfig } = baseSetup());
	});

	beforeEach(() => {
		mock = getAxiosMock();
		setActivePinia(createPinia());
		vi.clearAllMocks();
		posthogMock.config.publicKey = bootstrap.projectToken;
		posthogMock.client.__loaded = false;
		posthogMock.client.init.mockImplementation(() => {
			posthogMock.client.__loaded = true;
		});
		posthogMock.client.get_distinct_id.mockReturnValue(bootstrap.distinctId);
	});

	afterEach(() => {
		useSettingsStore().$reset();
		mock.restore();
	});

	test('Should allow only known flags and field-specific inventory buckets in native person updates', () => {
		const flags = {
			has_music_libraries: true, has_plex_servers: false, has_private: true, has_libraries: 'private',
			plex_server_count_bucket: '2-5', plex_library_count_bucket: '11+', media_item_count_bucket: 'private',
		};
		const result = sanitizeCapture({
			uuid: bootstrap.distinctId, event: '$set', properties: { $set: flags }, $set: flags, $set_once: flags,
		}, privacyRouter);
		expect(result?.$set).toEqual({ has_music_libraries: true, has_plex_servers: false, plex_server_count_bucket: '2-5' });
		expect(result?.properties.$set).toEqual(result?.$set);
		expect(result?.$set_once).toEqual({});
	});

	test('Should publish only changed authenticated eligibility and never publish a logout as empty inventory', async () => {
		const global = useGlobalStore();
		global.config = appConfig;
		mock.onGet(TelemetryPaths.getBrowserTelemetryBootstrapEndpoint()).reply(200, generateResultDTO(bootstrap));
		runPlugin(privacyRouter, new Map());
		await flushPromises();
		const updates = posthogMock.client.setPersonProperties;
		expect(updates).toHaveBeenCalledExactlyOnceWith({ $app_version: bootstrap.releaseVersion, build_date: bootstrap.buildDate });
		updates.mockClear();
		useServerStore().servers = [1, 2].map((id) => generatePlexServer({ id, partialData: { owned: id === 1, isEnabled: true } }));
		const libraries = useLibraryStore();
		libraries.libraries = [PlexMediaType.MusicArtist, PlexMediaType.Movie, PlexMediaType.MusicArtist].map((type, i) =>
			generatePlexLibrary({ seed: new Seed(40 + i), plexServerId: i + 1, type, partialData: { isEnabled: true, count: 499 } }));
		const integrations = useIntegrationStore();
		integrations.items = [IntegrationType.Apprise, IntegrationType.Sonarr, IntegrationType.Radarr].map((type) => ({
			id: type, type, name: 'private', baseUrl: 'https://private.test', enabled: type !== IntegrationType.Sonarr, configured: type !== IntegrationType.Radarr,
		}));
		await flushPromises();
		expect(updates).not.toHaveBeenCalled();
		global.featureProfileReady = true;
		await flushPromises();
		expect(updates).toHaveBeenCalledExactlyOnceWith({
			has_sonarr_integration: false, has_radarr_integration: false, has_notification_integration: true,
			has_apprise_integration: true, has_webhook_integration: false, has_custom_download_paths: false,
			has_multiple_plex_accounts: false, has_multiple_plex_servers: true, has_music_libraries: true,
			has_photo_libraries: false, has_libraries: true, has_plex_servers: true, has_comparable_libraries: false,
			has_owned_servers: true, has_shared_servers: true, plex_server_count_bucket: '2-5',
			plex_library_count_bucket: '1-5', media_item_count_bucket: '1-999',
		});
		integrations.items = [...integrations.items];
		libraries.libraries[0]!.count = 500;
		await flushPromises();
		expect(updates).toHaveBeenCalledOnce();
		libraries.libraries[1]!.type = PlexMediaType.MusicArtist;
		await flushPromises();
		expect(updates).toHaveBeenLastCalledWith(expect.objectContaining({ has_comparable_libraries: true }));
		libraries.libraries[0]!.count = 501;
		await flushPromises();
		expect(updates).toHaveBeenLastCalledWith(expect.objectContaining({ media_item_count_bucket: '1k-9k' }));
		await global.resetSession();
		await flushPromises();
		expect(updates).toHaveBeenCalledTimes(3);
	});

	test.each(['$pageview', '$pageleave', 'navigation'])('Should use registered routes and retain GeoIP and correlation for %s', (event) => {
		const path = '/reaparr/movies/42/details/321';
		const url = `${window.location.origin}${path}?search=private#details`;
		const route = '/movies/:libraryId/details/:movieId';
		const result = sanitizeCapture({
			uuid: '00000000-0000-4000-8000-000000000030', event,
			properties: {
				token: bootstrap.projectToken, distinct_id: bootstrap.distinctId, $session_id: 'session', $window_id: 'window',
				$pageview_id: 'page', $app_version: bootstrap.releaseVersion, $geoip_disable: true,
				$current_url: url, $pathname: path, $session_entry_url: `${window.location.origin}/reaparr/login?from=private`,
				$prev_pageview_pathname: '/reaparr/settings/advanced', $prev_pageview_duration: 4.25,
				$browser: 'Chrome', $browser_version: '140.3.1', $os: 'Linux', $device_type: 'Desktop',
				$raw_user_agent: 'private', $device_model: 'Pixel 7', $host: 'private', $referrer: url, title: 'private',
				$timezone: 'Europe/Amsterdam', $timezone_offset: -60,
				$lib_custom_api_host: 'private', $session_entry_referring_domain: 'private',
				utm_source: 'private', gclid: 'private', ph_keyword: 'private',
				$set: { $current_url: url, $host: 'private' },
				$set_once: { $initial_pathname: path, $initial_referrer: url, $initial_browser_version: 140.3 },
			},
			$set: { $app_version: bootstrap.releaseVersion, $current_url: '/outside-base', $geoip_disable: true },
			$set_once: { $initial_current_url: url, $initial_referring_domain: 'private', $initial_pathname: '/reaparr/unregistered' },
		}, privacyRouter);

		expect(result?.properties).toEqual({
			token: bootstrap.projectToken, distinct_id: bootstrap.distinctId, $session_id: 'session', $window_id: 'window',
			$pageview_id: 'page', $app_version: bootstrap.releaseVersion, $geoip_disable: false,
			$current_url: route, $pathname: route, $session_entry_url: '/login',
			$prev_pageview_pathname: '/settings/advanced', $prev_pageview_duration: 4.25,
			$browser: 'Chrome', $browser_version: 140, $os: 'Linux', $device_type: 'Desktop',
			$device_model: 'Pixel 7', $timezone: 'Europe/Amsterdam', $timezone_offset: -60,
			$set: { $current_url: route }, $set_once: { $initial_pathname: route, $initial_browser_version: 140 },
		});
		expect(result?.$set).toEqual({ $app_version: bootstrap.releaseVersion });
		expect(result?.$set_once).toEqual({ $initial_current_url: route });
	});

	test.each(['$autocapture', '$rageclick', '$dead_click'])('Should keep only structural interaction details for %s', (event) => {
		const result = sanitizeCapture({
			uuid: '00000000-0000-4000-8000-000000000031', event,
			properties: {
				$event_type: 'click', $dead_click_last_mutation_timestamp: 1234, $input_value: 'private',
				$selected_content: 'private', $external_click_url: 'https://private.test', custom_label: 'private',
				$elements_chain: 'button.private:text="private"nth-child="2"nth-of-type="1"',
				$element_selectors: ['.q-btn', '#private', '[data-cy="account-card-id-7"]'],
				$elements: [{
					tag_name: 'button', nth_child: 2, nth_of_type: 1, classes: ['q-btn', 'private'],
					'attr__data-cy': 'login-submit-button', $el_text: 'private', attr__href: 'https://private.test',
					attr__title: 'private', 'attr__aria-label': 'private', attr__id: 'private', attr__value: 'private',
				}, { tag_name: 'div', nth_child: 1, nth_of_type: 1, 'attr__data-cy': 'account-card-id-7' }],
			},
		}, privacyRouter);

		expect(result?.properties).toEqual({
			$geoip_disable: false, $event_type: 'click', $dead_click_last_mutation_timestamp: 1234,
			$element_selectors: ['.q-btn'],
			$elements: [
				{ tag_name: 'button', nth_child: 2, nth_of_type: 1, classes: ['q-btn'], 'attr__data-cy': 'login-submit-button' },
				{ tag_name: 'div', nth_child: 1, nth_of_type: 1 },
			],
		});
	});

	test('Should retain the masked SDK hierarchy when no element array is sent', () => {
		const chain = 'button:nth-child="2"nth-of-type="1";body:nth-child="1"nth-of-type="1"';
		const result = sanitizeCapture({
			uuid: '00000000-0000-4000-8000-000000000032', event: '$autocapture', properties: { $elements_chain: chain },
		}, privacyRouter);
		expect(result?.properties.$elements_chain).toBe(chain);
	});

	test('Should merge buffered heatmap points by registered route without exposing URLs', () => {
		const click = { x: 10, y: 20, target_fixed: true, type: 'click' };
		const movement = { x: 13, y: 24, target_fixed: false, type: 'mousemove' };
		const result = sanitizeCapture({
			uuid: '00000000-0000-4000-8000-000000000033', event: '$$heatmap',
			properties: { $heatmap_data: {
				[`${window.location.origin}/reaparr/movies/1/details/2?q=private`]: [{ ...click, label: 'private' }],
				[`${window.location.origin}/reaparr/movies/3/details/4#private`]: [movement],
				'https://external.test/reaparr/login': [click],
			} },
		}, privacyRouter);
		expect(result?.properties.$heatmap_data).toEqual({ '/movies/:libraryId/details/:movieId': [click, movement] });
	});

	test('Should retain Web Vitals measurements without navigation URLs or DOM targets', () => {
		const result = sanitizeCapture({
			uuid: '00000000-0000-4000-8000-000000000034', event: '$web_vitals',
			properties: {
				$web_vitals_LCP_value: 123.45,
				$web_vitals_LCP_event: {
					name: 'LCP', value: 123.45, timestamp: 456, $session_id: 'session', $current_url: 'private', navigationURL: 'private',
					attribution: { url: 'private', target: '#private', resourceLoadDuration: 42.75 },
				},
			},
		}, privacyRouter);
		expect(result?.properties.$web_vitals_LCP_value).toBe(123.45);
		expect(result?.properties.$web_vitals_LCP_event).toEqual({
			name: 'LCP', value: 123.45, timestamp: 456, $session_id: 'session', attribution: { resourceLoadDuration: 42.75 },
		});
	});

	test('Should preserve masked replay metadata while excluding exception requests and responses', () => {
		// Arrange / Act
		const url = redactUrlCredentials('https://user:password@example.test/path?q=movie&path=%2Fhome%2Falice%2FMovies&token=secret&page=2#details');
		expect(url).toBe('https://example.test/path?q=%5Bredacted%5D&path=%5Bredacted%5D&token=%5Bredacted%5D&page=2#details');
		expect(redactUrlCredentials('https://example.test/#/login?token=secret&tab=details'))
			.toBe('https://example.test/#/login?token=%5Bredacted%5D&tab=details');
		expect(redactUrlCredentials('https://example.test/#access_token=secret&tab=details'))
			.toBe('https://example.test/#access_token=%5Bredacted%5D&tab=details');
		expect(maskReplayAttribute('href', 'https://user:password@example.test/path?q=movie&page=2#fragment'))
			.toBe('https://example.test/path?q=%5Bredacted%5D&page=2#fragment');
		const maskedNetwork = maskReplayNetworkRequest({
			name: 'https://user:password@example.test/api/FolderPath/directory?path=%2Fhome%2Falice%2FMovies&q=movie&page=2#fragment',
			entryType: 'resource', startTime: 0, duration: 12,
			requestHeaders: { Authorization: 'Bearer secret', 'Content-Type': 'application/json' },
			responseHeaders: { 'Set-Cookie': 'secret', 'X-Request-ID': 'request-123' },
			requestBody: JSON.stringify({ search: 'exact search', password: 'secret', nested: { apiKey: 'secret', page: 2 } }),
			responseBody: JSON.stringify({ result: 'found', accessToken: 'secret' }),
		} satisfies CapturedNetworkRequest);
		// Assert
		expect(maskedNetwork).toEqual({
			name: 'https://example.test/api/FolderPath/directory?path=%5Bredacted%5D&q=%5Bredacted%5D&page=2#fragment',
			entryType: 'resource', startTime: 0, duration: 12,
		});
		const exception = sanitizeCapture({ uuid: '00000000-0000-4000-8000-000000000001', event: '$exception', properties: {
			token: bootstrap.projectToken, request: { body: { search: 'movie', password: 'secret' } },
			response: { headers: { Authorization: 'Bearer secret', 'Content-Type': 'application/json' }, data: { found: true } },
			$current_url: 'https://user:password@example.test/page?q=movie#fragment',
		}, $set_once: { $initial_current_url: 'https://example.test/start?q=movie#details' } } satisfies CaptureResult, privacyRouter);
		expect(exception).not.toBeNull();
		expect(exception!.properties).toEqual({ token: bootstrap.projectToken, $geoip_disable: false });
		expect(exception!.properties).not.toHaveProperty('$current_url');
		expect(exception!.$set_once).toEqual({});

		const snapshot = sanitizeCapture({
			uuid: '00000000-0000-4000-8000-000000000002',
			event: '$snapshot',
			properties: {
				token: bootstrap.projectToken,
				$snapshot_data: [{
					type: 4,
					data: {
						href: 'https://user:password@example.test/replay?q=secret#fragment',
					},
				}],
			},
		} satisfies CaptureResult, privacyRouter);
		expect(snapshot).not.toBeNull();
		expect(snapshot!.properties.token).toBe(bootstrap.projectToken);
		expect(snapshot!.properties?.$snapshot_data).toEqual([{
			type: 4,
			data: {
				href: 'https://user:password@example.test/replay?q=secret#fragment',
			},
		}]);
	});

	test.each([
		'ResizeObserver loop completed with undelivered notifications.',
		'ResizeObserver loop limit exceeded',
		'null is not an object (evaluating \'autofillFieldData.autoCompleteType.includes\')',
		'undefined is not an object (evaluating \'autofillFieldData.autoCompleteType.includes\')',
	])('Should drop benign browser noise exceptions before sending (%s)', (message) => {
		// Arrange
		const listEvent: CaptureResult = {
			uuid: '00000000-0000-4000-8000-000000000010',
			event: '$exception',
			properties: {
				token: bootstrap.projectToken,
				$exception_list: [{ type: 'Error', value: message }],
			},
		};
		const flatEvent: CaptureResult = {
			uuid: '00000000-0000-4000-8000-000000000011',
			event: '$exception',
			properties: {
				token: bootstrap.projectToken,
				$exception_message: message,
			},
		};

		// Act / Assert
		expect(sanitizeCapture(listEvent, privacyRouter)).toBeNull();
		expect(sanitizeCapture(flatEvent, privacyRouter)).toBeNull();
	});

	test('Should retain genuine exception structure while removing message, stack, and arbitrary context', () => {
		// Arrange
		const appException: CaptureResult = {
			uuid: '00000000-0000-4000-8000-000000000012',
			event: '$exception',
			properties: {
				token: bootstrap.projectToken,
				distinct_id: bootstrap.distinctId, $session_id: 'session-123', $app_version: bootstrap.releaseVersion,
				$trace_id: '0123456789abcdef0123456789abcdef', $span_id: '0123456789abcdef',
				$exception_message: 'private message sentinel', $exception_level: 'error',
				$release_id: '0197e6db-9a73-7b91-9e80-4e1b7158db5c',
				$exception_list: [{
					type: 'TypeError', value: 'Cannot read properties of undefined (reading \'private list sentinel\')',
					mechanism: { exception_id: 0, handled: false, type: 'onerror', data: 'private mechanism sentinel' },
					data: { password: 'private exception sentinel' },
					stacktrace: { type: 'raw', context: 'private stack sentinel', frames: [
						{ filename: 'https://private.test/app.js?token=secret', function: 'external', lineno: 17, colno: 4 },
						{ filename: '/private/media.mkv', function: 'notCode' },
						{ filename: '/vendor/index.js', in_app: false, function: 'vendor' },
						{ filename: `${window.location.origin}/_nuxt/app.js?token=sentinel#private`, function: 'Page.render', lineno: 18, colno: 2,
							chunk_id: '0197e6db-9a73-7b91-9e80-4e1b7158db5d',
							abs_path: '/private/path', context_line: 'private source sentinel', vars: { token: 'sentinel' },
							pre_context: ['private before sentinel'], post_context: ['private after sentinel'] },
					] },
				}, {
					type: 'Error', value: 'private cause sentinel',
					mechanism: { type: 'chained', source: 'cause', parent_id: 0, exception_id: 1 },
					stacktrace: { type: 'raw', frames: [
						{ filename: 'src/inner.vue', function: 'loadData', lineno: 3, colno: 1 },
						{ filename: '/_nuxt/entry.js', function: 'private function sentinel', chunk_id: 'private chunk sentinel', lineno: 1, colno: 721 },
					] },
				}],
				$exception_stack_trace_raw: 'private raw stack sentinel',
				$exception_steps: [{ message: 'private step sentinel' }],
				$exception_fingerprint: 'private fingerprint sentinel', operation: 'render', http_status_code: 503,
				request: { url: 'https://private.test', body: 'private request sentinel' },
				context: { details: 'private unprefixed context sentinel' },
			},
		};

		// Act
		const sanitized = sanitizeCapture(appException, privacyRouter);

		// Assert
		expect(sanitized).not.toBeNull();
		expect(sanitized!.properties.$exception_message).toBeUndefined();
		expect(sanitized!.properties.$exception_stack_trace_raw).toBeUndefined();
		expect(sanitized!.properties).toMatchObject({
			distinct_id: bootstrap.distinctId, $session_id: 'session-123', $app_version: bootstrap.releaseVersion,
			$trace_id: '0123456789abcdef0123456789abcdef', $span_id: '0123456789abcdef',
			operation: 'render', http_status_code: 503, $exception_level: 'error', $geoip_disable: false,
			$release_id: '0197e6db-9a73-7b91-9e80-4e1b7158db5c',
		});
		expect(sanitized!.properties.request).toBeUndefined();
		expect(sanitized!.properties.context).toBeUndefined();
		expect(sanitized!.properties.$exception_list).toEqual([{
			type: 'TypeError', value: 'Cannot read property of undefined', mechanism: { exception_id: 0, handled: false, type: 'onerror' },
			stacktrace: { type: 'raw', frames: [{
				platform: 'web:javascript', in_app: true, filename: 'app.js', lineno: 18, colno: 2, function: 'Page.render',
				chunk_id: '0197e6db-9a73-7b91-9e80-4e1b7158db5d',
			}] },
		}, {
			type: 'Error', value: 'Error', mechanism: { type: 'chained', source: 'cause', parent_id: 0, exception_id: 1 },
			stacktrace: { type: 'raw', frames: [
				{ platform: 'web:javascript', in_app: true, filename: 'inner.vue', lineno: 3, colno: 1, function: 'loadData' },
				{ platform: 'web:javascript', in_app: true, filename: 'entry.js', lineno: 1, colno: 721, function: '?' },
			] },
		}]);
		expect(JSON.stringify(sanitized)).not.toContain('sentinel');
	});

	test('Should retain flat genuine exception events without diagnostic text', () => {
		const sanitized = sanitizeCapture({
			uuid: '00000000-0000-4000-8000-000000000013',
			event: '$exception',
			properties: {
				$exception_message: 'flat exception privacy sentinel',
				$exception_type: 'TypeError',
				$exception_function: 'unsafe function text',
				$exception_filename: '/private/path/main.js',
				$exception_lineno: 21,
				$exception_colno: 5,
				$exception_fingerprint: 'privacy sentinel',
				$release_id: 'https://private.test/privacy sentinel',
				stage: 'request', status_code: 502,
			},
		} satisfies CaptureResult, privacyRouter);

		expect(sanitized).not.toBeNull();
		expect(sanitized!.properties.$exception_type).toBe('TypeError');
		expect(sanitized!.properties.$exception_function).toBeUndefined();
		expect(sanitized!.properties.$exception_filename).toBe('main.js');
		expect(sanitized!.properties.$exception_lineno).toBe(21);
		expect(sanitized!.properties.$exception_colno).toBe(5);
		expect(sanitized!.properties.$exception_fingerprint).toBeUndefined();
		expect(sanitized!.properties.stage).toBe('request');
		expect(sanitized!.properties.status_code).toBe(502);
		expect(JSON.stringify(sanitized)).not.toContain('privacy sentinel');
	});

	test('Should preserve SVG paint and local references without retaining remote URL credentials', () => {
		// Arrange
		const style = 'fill:url(#gradient);background:url("https://user:password@example.test/image.png?token=secret#private")';
		const svgUse = document.createElementNS('http://www.w3.org/2000/svg', 'use');

		// Act / Assert
		expect(maskReplayAttribute('fill', '#fff')).toBe('#fff');
		expect(maskReplayAttribute('stroke', '#123456')).toBe('#123456');
		expect(maskReplayAttribute('href', '#logo', svgUse)).toBe('#logo');
		expect(maskReplayAttribute('xlink:href', '#gradient', svgUse)).toBe('#gradient');
		expect(maskReplayAttribute('href', '#private')).toContain('#private');
		expect(maskReplayAttribute('style', style)).toBe('fill:url(#gradient);background:url("https://example.test/image.png?token=%5Bredacted%5D#private")');
		expect(maskReplayAttribute('style', `filter:url(${window.location.href.split('#', 1)[0]}#gradient)`)).toBe('filter:url(#gradient)');
		expect(maskReplayAttribute('xlink:href', 'https://user:password@example.test/icons.svg?token=secret#logo')).toBe('https://example.test/icons.svg?token=%5Bredacted%5D#logo');
	});

	test('Should exclude telemetry traffic and preserve safe encoded URL parameters', () => {
		// Arrange
		const request = { name: '/base/e/s/', entryType: 'resource', startTime: 0, duration: 1 } satisfies CapturedNetworkRequest;
		// Act / Assert
		expect(maskReplayNetworkRequest(request)).toBeNull();
		for (const alias of ['submit', 'submit-batch']) {
			expect(maskReplayNetworkRequest({ ...request, name: `/base/e/${alias}/` })).toBeNull();
		}
		const url = new URL(redactUrlCredentials('https://example.test/?tag=one&tag=two&q=secret&path=%2Fhome%2Falice&redirect=https%3A%2F%2Fexample.test%2F%3Ftoken%3Dsecret#token=secret&tab=details'));
		expect(url.searchParams.getAll('tag')).toEqual(['one', 'two']);
		expect(url.searchParams.get('q')).toBe('[redacted]');
		expect(url.searchParams.get('path')).toBe('[redacted]');
		expect(url.searchParams.get('redirect')).toBe('https://example.test/?token=%5Bredacted%5D');
		expect(new URLSearchParams(url.hash.slice(1)).get('token')).toBe('[redacted]');
		expect(new URLSearchParams(url.hash.slice(1)).get('tab')).toBe('details');
		expect(url.href).not.toContain('secret');
		const formRequest = maskReplayNetworkRequest({ ...request, name: '/api/debug', requestBody: 'search=movie&password=secret' });
		expect(formRequest).not.toHaveProperty('requestBody');
		const textResponse = maskReplayNetworkRequest({ ...request, name: '/api/debug', responseBody: 'ordinary failure details' });
		expect(textResponse).not.toHaveProperty('responseBody');
	});

	test.each([
		'/api/Integration',
		'/api/Integration/Apprise/123',
		'/base/api/integration/webhooks/Connection',
	])('Should exclude credential-bearing integration traffic from replay (%s)', (name) => {
		const request = {
			name,
			entryType: 'resource',
			startTime: 0,
			duration: 1,
			requestBody: '{"headerValue":"draft-secret"}',
			responseBody: '{"value":{"url":"https://receiver.example.test/private-path","headerValue":"saved-secret"}}',
		} satisfies CapturedNetworkRequest;

		expect(maskReplayNetworkRequest(request)).toBeNull();
	});

	test.each(['/api/PlexAccount', '/api/PlexAccount/7', '/base/api/PlexAccount/generate-token/7', '/api/PlexAccount/validate/token'])(
		'Should exclude account traffic from replay (%s)', (name) => {
			expect(maskReplayNetworkRequest({
				name, entryType: 'resource', startTime: 0, duration: 1,
				requestBody: JSON.stringify({ username: 'private-user', manualAuthenticationToken: 'request-secret' }),
				responseBody: 'Account with username private-user already exists',
			})).toBeNull();
		},
	);

	test('Should redact account references without losing unrelated media event fields', () => {
		const masked = sanitizeCapture({
			uuid: '00000000-0000-4000-8000-000000000019', event: 'media',
			properties: {
				token: bootstrap.projectToken, activeAccountId: 7, access: [{ plexAccountId: 7, plexAccountName: 'private-user' }],
				title: 'Inception', plexLibraryId: 3, plexServerId: 1, uuid: 'media-uuid',
				context: [{ target: 'navigation_drawer', href: 'https://private.test', $host: 'private.test', title: 'private' }],
			},
		}, privacyRouter);
		expect(masked?.properties).not.toHaveProperty('title');
		expect(masked?.properties.context).toEqual([{ target: 'navigation_drawer' }]);
		expect(masked?.properties).toMatchObject({
			activeAccountId: '[redacted]', access: [{ plexAccountId: '[redacted]', plexAccountName: '[redacted]' }],
			plexLibraryId: 3, plexServerId: 1, uuid: 'media-uuid',
		});
	});

	test('Should mask Plex account identifiers and display data in replay attributes', () => {
		// Arrange
		const selectorItem = document.createElement('div');
		selectorItem.setAttribute('data-cy', 'refresh-account-7-btn');
		const card = document.createElement('div');
		card.setAttribute('data-cy', 'account-card-id-7');

		// Act / Assert
		expect(maskReplayAttribute('data-cy', 'refresh-account-access-tab-7')).toBe('[redacted]');
		expect(maskReplayAttribute('data-cy', 'refresh-account-access-tree-7')).toBe('[redacted]');
		expect(maskReplayAttribute('name', '7', selectorItem)).toBe('[redacted]');
		expect(maskReplayAttribute('aria-label', 'Display Name', selectorItem)).toBe('[redacted]');
		expect(maskReplayAttribute('title', 'Display Name', card)).toBe('[redacted]');
		expect(maskReplayAttribute('data-cy', 'refresh-account-access-loading')).toBe('refresh-account-access-loading');
		expect(maskReplayAttribute('data-cy', 'login-username-input')).toBe('login-username-input');
	});

	test('Should initialize from public bootstrap before login and continue through logout', async () => {
		// Arrange
		const globalStore = useGlobalStore();
		globalStore.config = appConfig;
		posthogMock.client.get_distinct_id.mockReturnValue('stale-id');
		mock.onGet(TelemetryPaths.getBrowserTelemetryBootstrapEndpoint())
			.reply(200, generateResultDTO(bootstrap));
		const currentRoute = ref({ path: '/login' });
		let afterEachHook: ((to: { path: string }, from: { path: string }, failure?: unknown) => void) | undefined;
		const router = {
			currentRoute,
			afterEach: vi.fn((callback: NonNullable<typeof afterEachHook>) => {
				afterEachHook = callback;
			}),
		} as unknown as Router;
		const hooks = new Map<string, PluginHook>();

		// Act
		runPlugin(router, hooks);
		posthogMock.provide.mock.calls[0]![1].generalSettingsChanged();
		expect(posthogMock.client.init).not.toHaveBeenCalled();
		expect(posthogMock.client.identify).not.toHaveBeenCalled();
		expect(posthogMock.client.capture).not.toHaveBeenCalled();
		await vi.waitFor(() => expect(posthogMock.client.identify).toHaveBeenCalledExactlyOnceWith(bootstrap.distinctId, {
			$app_version: bootstrap.releaseVersion,
			build_date: bootstrap.buildDate,
		}));
		const authenticationStore = useAuthenticationStore();
		authenticationStore.isLoggedIn = true;
		authenticationStore.isLoggedIn = false;
		// A backend 401 invokes the global session reset; telemetry must stay active.
		await useGlobalStore().resetSession();
		const originalError = new Error('browser exception');
		hooks.get('vue:error')?.(originalError);
		afterEachHook?.({ path: '/settings' }, { path: '/login' });
		afterEachHook?.({ path: '/settings' }, { path: '/settings' });
		afterEachHook?.({ path: '/details' }, { path: '/settings' }, new Error('navigation failed'));
		afterEachHook?.({ path: '/login' }, { path: '/details' });

		// Assert
		expect(mock.history.get.filter((request) => request.url === TelemetryPaths.getBrowserTelemetryBootstrapEndpoint())).toHaveLength(1);
		expect(posthogMock.client.init).toHaveBeenCalledExactlyOnceWith(bootstrap.projectToken, expect.objectContaining({
			api_host: '/e', capture_performance: { web_vitals: true }, ip: true,
			mask_all_text: true, mask_all_element_attributes: true,
			session_recording: expect.objectContaining({ recordBody: false, recordHeaders: false }),
		}));
		expect(posthogMock.client.opt_out_capturing).not.toHaveBeenCalled();
		expect(posthogMock.client.opt_in_capturing).toHaveBeenCalledExactlyOnceWith({ captureEventName: false });
		expect(posthogMock.client.opt_in_capturing.mock.invocationCallOrder[0]!)
			.toBeLessThan(posthogMock.client.identify.mock.invocationCallOrder[0]!);
		expect(posthogMock.client.startSessionRecording).toHaveBeenCalledOnce();
		expect(posthogMock.client.unregister).toHaveBeenCalledWith('environment');
		expect(posthogMock.client.unregister).toHaveBeenCalledWith('release');
		expect(posthogMock.client.unregister).toHaveBeenCalledWith('release_version');
		expect(posthogMock.client.unregister.mock.invocationCallOrder.at(-1)!)
			.toBeLessThan(posthogMock.client.register.mock.invocationCallOrder[0]!);
		expect(posthogMock.client.register).toHaveBeenCalledWith(expect.objectContaining({
			release_channel: 'dev', runtime_environment: 'Production', runtime_mode: 'docker', runtime_identifier: 'linux-x64',
			platform: bootstrap.platform,
		}));
		expect(posthogMock.client.register).toHaveBeenCalledWith(expect.objectContaining({ $app_version: bootstrap.releaseVersion, build_date: bootstrap.buildDate }));
		expect(posthogMock.client.identify).toHaveBeenCalledWith(bootstrap.distinctId, {
			$app_version: bootstrap.releaseVersion,
			build_date: bootstrap.buildDate,
		});
		expect(posthogMock.client.startExceptionAutocapture).toHaveBeenCalledOnce();
		expect(posthogMock.client.reset).toHaveBeenCalledOnce();
		expect(posthogMock.client.captureException).toHaveBeenCalledExactlyOnceWith(originalError, { operation: 'Vue' });
		expect(posthogMock.client.capture.mock.calls.filter(([event]) => event === '$pageview')).toHaveLength(3);
		expect(posthogMock.client.stopSessionRecording).not.toHaveBeenCalled();
		expect(posthogMock.client.stopExceptionAutocapture).not.toHaveBeenCalled();
		expect(posthogMock.client.identify).toHaveBeenCalledExactlyOnceWith(bootstrap.distinctId, {
			$app_version: bootstrap.releaseVersion,
			build_date: bootstrap.buildDate,
		});
		expect(posthogMock.client.identify.mock.invocationCallOrder[0]!)
			.toBeLessThan(posthogMock.client.capture.mock.invocationCallOrder[0]!);
		expect(posthogMock.client.set_config).toHaveBeenCalledWith(expect.objectContaining({
			autocapture: true,
			capture_pageview: false,
			capture_pageleave: true,
			capture_exceptions: true,
			disable_session_recording: false,
			rageclick: true,
			capture_dead_clicks: true,
			capture_heatmaps: true,
		}));
		expect(posthogMock.client.register).toHaveBeenCalledWith(expect.objectContaining({ $geoip_disable: false }));
		const recording = posthogMock.client.init.mock.calls[0]![1].session_recording;
		const background = document.createElement('canvas');
		background.classList.add('vanta-canvas');
		const privateCanvas = document.createElement('canvas');
		expect(recording?.canvasCapture?.maskRegionsFn?.(background)).toEqual([]);
		expect(recording?.canvasCapture?.maskRegionsFn?.(privateCanvas)).toBeNull();
		expect(posthogMock.client.set_config).toHaveBeenCalledWith({
			tracing_headers: [new URL(appConfig.baseUrl).hostname],
		});
	});

	test('Should reset a different persisted identity only when the public bootstrap arrives', async () => {
		// Arrange
		posthogMock.client.get_distinct_id.mockReturnValue('previous-account');
		useGlobalStore().config = appConfig;
		mock.onGet(TelemetryPaths.getBrowserTelemetryBootstrapEndpoint())
			.reply(200, generateResultDTO(bootstrap));

		// Act
		runPlugin({ currentRoute: ref({ path: '/login' }), afterEach: vi.fn() } as unknown as Router, new Map());
		expect(posthogMock.client.reset).not.toHaveBeenCalled();
		await vi.waitFor(() => expect(posthogMock.client.identify).toHaveBeenCalledExactlyOnceWith(bootstrap.distinctId, {
			$app_version: bootstrap.releaseVersion,
			build_date: bootstrap.buildDate,
		}));

		// Assert
		expect(posthogMock.client.reset).toHaveBeenCalledOnce();
		expect(posthogMock.client.reset.mock.invocationCallOrder[0])
			.toBeLessThan(posthogMock.client.opt_in_capturing.mock.invocationCallOrder[0]!);
	});

	test('Should preserve the persisted identity when the plugin reloads', async () => {
		// Arrange
		useGlobalStore().config = appConfig;
		posthogMock.client.get_distinct_id.mockReturnValue('stale-id');
		mock.onGet(TelemetryPaths.getBrowserTelemetryBootstrapEndpoint())
			.reply(200, generateResultDTO(bootstrap));

		// Act
		runPlugin({ currentRoute: ref({ path: '/login' }), afterEach: vi.fn() } as unknown as Router, new Map());
		await vi.waitFor(() => expect(posthogMock.client.identify).toHaveBeenCalledExactlyOnceWith(bootstrap.distinctId, {
			$app_version: bootstrap.releaseVersion,
			build_date: bootstrap.buildDate,
		}));
		vi.clearAllMocks();
		posthogMock.client.__loaded = true;
		posthogMock.client.get_distinct_id.mockReturnValue(bootstrap.distinctId);
		const upgraded = { ...bootstrap, releaseVersion: '0.41.0-dev.2', buildDate: '2026-11-30T12:34:56Z' };
		mock.onGet(TelemetryPaths.getBrowserTelemetryBootstrapEndpoint())
			.reply(200, generateResultDTO(upgraded));
		runPlugin({ currentRoute: ref({ path: '/login' }), afterEach: vi.fn() } as unknown as Router, new Map());
		await vi.waitFor(() => expect(posthogMock.client.startSessionRecording).toHaveBeenCalledOnce());

		// Assert
		expect(posthogMock.client.reset).not.toHaveBeenCalled();
		expect(posthogMock.client.identify).not.toHaveBeenCalled();
		expect(posthogMock.client.setPersonProperties).toHaveBeenCalledExactlyOnceWith({
			$app_version: upgraded.releaseVersion,
			build_date: upgraded.buildDate,
		});
		expect(posthogMock.client.startSessionRecording).toHaveBeenCalledOnce();
	});

	test.each([
		['/e/i/v0/e/', '/e/submit/'],
		['/client/e/i/v0/e/', '/client/e/submit/'],
		['/e/e/', '/e/submit-batch/'],
		['/e/s/', '/e/s/'],
		['/e/static/recorder.js', '/e/static/recorder.js'],
		['/e/i/v0/e/other', '/e/i/v0/e/other'],
	])('Should map only event capture paths (%s)', async (path, expectedPath) => {
		// Arrange
		const url = new URL(path + '?retry_count=1&compression=gzip', 'https://reaparr.example.test');
		useGlobalStore().config = appConfig;
		mock.onGet(TelemetryPaths.getBrowserTelemetryBootstrapEndpoint()).reply(200, generateResultDTO(bootstrap));
		runPlugin({ afterEach: vi.fn() } as unknown as Router, new Map());
		await flushPromises();
		const rewrite = posthogMock.client.init.mock.calls[0]![1].rewriteRequestPath!;

		// Act
		const rewrittenUrl = rewrite(url);

		// Assert
		expect(rewrittenUrl.href).toBe(`https://reaparr.example.test${expectedPath}?retry_count=1&compression=gzip`);
	});

	test('Should skip bootstrap and SDK initialization without a build key', () => {
		// Arrange
		posthogMock.config.publicKey = '';
		useGlobalStore().config = appConfig;
		const hooks = new Map<string, PluginHook>();

		// Act
		runPlugin({ currentRoute: ref({ path: '/' }), afterEach: vi.fn() } as unknown as Router, hooks);
		const [, telemetry] = posthogMock.provide.mock.calls[0]!;
		telemetry.generalSettingsChanged();

		// Assert
		expect(mock.history.get.filter((request) => request.url === TelemetryPaths.getBrowserTelemetryBootstrapEndpoint())).toHaveLength(0);
		expect(posthogMock.client.init).not.toHaveBeenCalled();
		expect(posthogMock.client.capture).not.toHaveBeenCalled();
		expect(posthogMock.client.opt_in_capturing).not.toHaveBeenCalled();
		expect(posthogMock.client.set_config).not.toHaveBeenCalled();
	});

	test.each([200, 503])('Should never initialize or capture on null or failed bootstrap (%i)', async (status) => {
		useGlobalStore().config = appConfig;
		mock.onGet(TelemetryPaths.getBrowserTelemetryBootstrapEndpoint())
			.reply(status, status === 200 ? generateResultDTO(null) : generateFailedResultDTO({ statusCode: status }));
		const hooks = new Map<string, PluginHook>();
		runPlugin(privacyRouter, hooks);
		await flushPromises();
		posthogMock.provide.mock.calls[0]![1].generalSettingsChanged();
		hooks.get('vue:error')?.(new Error('not reported'));

		expect(mock.history.get.filter((request) => request.url === TelemetryPaths.getBrowserTelemetryBootstrapEndpoint())).toHaveLength(1);
		expect(posthogMock.client.init).not.toHaveBeenCalled();
		expect(posthogMock.client.opt_out_capturing).not.toHaveBeenCalled();
		expect(posthogMock.client.identify).not.toHaveBeenCalled();
		expect(posthogMock.client.opt_in_capturing).not.toHaveBeenCalled();
		expect(posthogMock.client.startSessionRecording).not.toHaveBeenCalled();
		expect(posthogMock.client.startExceptionAutocapture).not.toHaveBeenCalled();
		expect(posthogMock.client.capture).not.toHaveBeenCalled();
		expect(posthogMock.client.captureException).not.toHaveBeenCalled();
	});

	test('Should admit only new events after a disabled startup when telemetry is enabled in settings', async () => {
		// Arrange
		useGlobalStore().config = appConfig;
		const path = TelemetryPaths.getBrowserTelemetryBootstrapEndpoint();
		mock.onGet(path).replyOnce(200, generateResultDTO(null)).onGet(path).reply(200, generateResultDTO(bootstrap));
		useGlobalStore().featureProfileReady = true;
		const settings = generateSettingsModel({ config });
		settings.generalSettings.shareUsageAndErrorReports = false;
		settings.generalSettings.telemetryDisabledByEnvironment = false;
		mock.onGet(SettingsPaths.getUserSettingsEndpoint()).reply(200, generateResultDTO(settings));
		mock.onPut(SettingsPaths.updateUserSettingsEndpoint()).reply(200, generateResultDTO({
			...settings,
			generalSettings: { ...settings.generalSettings, shareUsageAndErrorReports: true },
		}));
		runPlugin(privacyRouter, new Map());
		await flushPromises();
		const telemetry = posthogMock.provide.mock.calls[0]![1];
		telemetry.generalSettingsChanged();
		expect(posthogMock.client.init).not.toHaveBeenCalled();
		expect(posthogMock.client.setPersonProperties).not.toHaveBeenCalled();

		vi.useFakeTimers();
		try {
			const settingsStore = useSettingsStore();
			await subscribeSpyTo(settingsStore.refreshSettings()).onComplete();

			// Act
			settingsStore.generalSettings.shareUsageAndErrorReports = true;
			expect(posthogMock.client.init).not.toHaveBeenCalled();
			await vi.advanceTimersByTimeAsync(600);

			// Assert
			expect(posthogMock.client.init).toHaveBeenCalledOnce();
			expect(posthogMock.client.setPersonProperties).toHaveBeenLastCalledWith(expect.objectContaining({ has_libraries: false }));
			expect(posthogMock.client.capture.mock.calls).toEqual([['$pageview']]);
			telemetry.generalSettingsChanged();
			expect(posthogMock.client.capture).toHaveBeenCalledTimes(2);
		} finally {
			vi.useRealTimers();
		}
	});

	test('Should avoid duplicate activation on settings load and stop capture when disabled in settings', async () => {
		// Arrange
		useGlobalStore().config = appConfig;
		mock.onGet(TelemetryPaths.getBrowserTelemetryBootstrapEndpoint()).reply(200, generateResultDTO(bootstrap));
		const settings = generateSettingsModel({ config });
		settings.generalSettings.shareUsageAndErrorReports = true;
		settings.generalSettings.telemetryDisabledByEnvironment = false;
		mock.onGet(SettingsPaths.getUserSettingsEndpoint()).reply(200, generateResultDTO(settings));
		mock.onPut(SettingsPaths.updateUserSettingsEndpoint()).reply(200, generateResultDTO({
			...settings,
			generalSettings: { ...settings.generalSettings, shareUsageAndErrorReports: false },
		}));
		runPlugin(privacyRouter, new Map());
		await flushPromises();

		vi.useFakeTimers();
		try {
			const settingsStore = useSettingsStore();
			await subscribeSpyTo(settingsStore.refreshSettings()).onComplete();
			expect(posthogMock.client.startSessionRecording).toHaveBeenCalledOnce();
			expect(posthogMock.client.stopSessionRecording).not.toHaveBeenCalled();

			// Act
			settingsStore.generalSettings.shareUsageAndErrorReports = false;
			await vi.advanceTimersByTimeAsync(600);
			posthogMock.provide.mock.calls[0]![1].generalSettingsChanged();

			// Assert
			expect(posthogMock.client.init).toHaveBeenCalledOnce();
			expect(posthogMock.client.stopSessionRecording).toHaveBeenCalledOnce();
			expect(posthogMock.client.opt_out_capturing).toHaveBeenCalledOnce();
			expect(posthogMock.client.stopExceptionAutocapture).toHaveBeenCalledOnce();
			expect(posthogMock.client.set_config).toHaveBeenLastCalledWith({
				autocapture: false,
				capture_pageleave: false,
				capture_exceptions: false,
				capture_performance: false,
				disable_session_recording: true,
				rageclick: false,
				capture_dead_clicks: false,
				capture_heatmaps: false,
				tracing_headers: [],
			});
			expect(posthogMock.client.capture).toHaveBeenCalledTimes(1);
		} finally {
			vi.useRealTimers();
		}
	});

	test('Should cancel an in-flight bootstrap when settings disable telemetry', async () => {
		// Arrange
		useGlobalStore().config = appConfig;
		const pendingBootstrap = Promise.withResolvers<[number, unknown]>();
		mock.onGet(TelemetryPaths.getBrowserTelemetryBootstrapEndpoint()).reply(() => pendingBootstrap.promise);
		const settings = generateSettingsModel({ config });
		settings.generalSettings.shareUsageAndErrorReports = false;
		settings.generalSettings.telemetryDisabledByEnvironment = false;
		mock.onGet(SettingsPaths.getUserSettingsEndpoint()).reply(200, generateResultDTO(settings));

		runPlugin(privacyRouter, new Map());

		// Act
		const refresh = subscribeSpyTo(useSettingsStore().refreshSettings());
		await refresh.onComplete();
		pendingBootstrap.resolve([200, generateResultDTO(bootstrap)]);
		await flushPromises();

		// Assert
		expect(posthogMock.client.init).not.toHaveBeenCalled();
		expect(posthogMock.client.capture).not.toHaveBeenCalled();
	});
});
