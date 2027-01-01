import client, { type CaptureResult, type CapturedNetworkRequest, type PostHogConfig } from 'posthog-js';
import { FolderType, IntegrationType, PlexMediaType } from '@dto';
import { isEqual } from 'lodash-es';
import type { Router } from 'vue-router';
import type { Subscription } from 'rxjs';
import { watch } from 'vue';
import { telemetryApi } from '@api';
import { useAccountStore, useFolderPathStore, useGlobalStore, useIntegrationStore, useLibraryStore, useServerStore, useSettingsStore } from '@store';
import type { BrowserTelemetryBootstrapDTO } from '@dto';
import { defineNuxtPlugin } from '#app';
import { createTelemetry } from '@composables/telemetry/createTelemetry';
// Bundle the version-pinned recorder adapter instead of downloading an unpatched recorder.
import 'posthog-js/dist/reaparr-recorder.mjs';

const exceptionAutocaptureConfig = {
	capture_unhandled_errors: true,
	capture_unhandled_rejections: true,
	capture_console_errors: false,
};

const collectorConfig = {
	autocapture: true,
	capture_pageview: false,
	capture_pageleave: true,
	capture_exceptions: true,
	disable_session_recording: false,
	rageclick: true,
	capture_dead_clicks: true,
	capture_heatmaps: true,
};

const replayUrlAttributes: Record<string, true> = {
	href: true,
	src: true,
	action: true,
	poster: true,
	formaction: true,
	background: true,
};
const replayUrlPropertyNames: Record<string, true> = {
	currenturl: true,
	initialcurrenturl: true,
	sessionentryurl: true,
	referrer: true,
	url: true,
	urlfull: true,
	href: true,
	src: true,
	pageurl: true,
	requesturl: true,
	responseurl: true,
	externalclickurl: true,
	stylesheeturl: true,
	imageurl: true,
};
const credentialPropertyNames: Record<string, true> = {
	authorization: true, proxyauthorization: true, apikey: true, password: true, confirmpassword: true, currentpassword: true, newpassword: true,
	cookie: true, cookies: true, setcookie: true, credential: true, credentials: true, secret: true, sid: true,
	headervalue: true, verificationcode: true,
	// Plex account personal data; replay must never retain these in captured bodies or headers.
	username: true, email: true, xplexusername: true, xplexemail: true,
};
// Plex account identifiers appear outside Plex account endpoints too (e.g. library access reports).
const plexAccountPropertyNames: Record<string, true> = {
	plexaccountid: true, plexaccountids: true, plexaccountname: true, plexaccountdisplayname: true,
	activeaccountid: true, accountid: true, xplexclientidentifier: true,
};
// data-cy/name values that embed a Plex account id or mark elements carrying account display data.
const plexAccountAttributePatterns: readonly RegExp[] = [
	/^refresh-account-\d+-btn$/i,
	/^refresh-account-access-(?:tab|tree)-\d+$/i,
	/^account-card-id-\d+$/i,
];
const ignoredBrowserExceptionPatterns: readonly RegExp[] = [
	/^ResizeObserver loop (?:completed with undelivered notifications\.?|limit exceeded)$/i,
	/autofillFieldData\.autoCompleteType\.includes/i,
];

function normalizedPropertyName(name: string): string {
	return name.replace(/[^a-zA-Z0-9]/g, '').toLowerCase();
}

function isCredentialProperty(name: string): boolean {
	const key = normalizedPropertyName(name);
	return key.endsWith('token') || key.endsWith('apikey') || credentialPropertyNames[key] === true;
}

function isSensitiveQueryParam(name: string): boolean {
	const key = normalizedPropertyName(name);
	return key === 'q' || key === 'query' || key === 'search' || key === 'filter' || key === 'directory' || key.endsWith('path');
}

function hasPlexAccountContext(element?: Element): boolean {
	if (!element) return false;
	const ownContext = element.getAttribute('data-cy');
	if (ownContext && plexAccountAttributePatterns.some((pattern) => pattern.test(ownContext))) return true;
	const container = element.closest('[data-cy]');
	const containerContext = container?.getAttribute('data-cy');
	return !!containerContext && /^refresh-account-access-tree-\d+$/i.test(containerContext);
}

/** Strip URLs (with credential parameters) and email addresses from free-form diagnostic text. */
function redactPersonalText(value: string): string {
	return value
		.replace(/[a-z][a-z0-9+.-]*:\/\/[^\s"'<>)]+/gi, (url) => redactUrlCredentials(url))
		.replace(/[\w.+-]+@[\w-]+(?:\.[\w-]+)+/g, '[redacted]');
}

function looksLikeUrl(value: string): boolean {
	const trimmed = value.trim();
	return /^(?:https?:)?\/\//i.test(trimmed)
		|| trimmed.startsWith('/')
		|| trimmed.startsWith('?')
		|| trimmed.startsWith('#');
}

/** Redact credential, account, search, and path parameters without dropping repeated diagnostic values or nested URLs. */
function redactParameters(parameters: URLSearchParams): void {
	for (const key of [...parameters.keys()]) {
		if (isCredentialProperty(key) || plexAccountPropertyNames[normalizedPropertyName(key)] || isSensitiveQueryParam(key)) {
			parameters.set(key, '[redacted]');
			continue;
		}
		const values = parameters.getAll(key);
		if (!values.some(looksLikeUrl)) continue;
		parameters.delete(key);
		for (const value of values) parameters.append(key, looksLikeUrl(value) ? redactUrlCredentials(value) : value);
	}
}

/** Retain diagnostic URL metadata while removing userinfo and credential parameter values. */
export function redactUrlCredentials(value: string): string {
	const trimmed = value.trim();
	if (!trimmed || !looksLikeUrl(trimmed)) return value;

	try {
		const baseUrl = typeof window === 'undefined' ? 'http://localhost/' : window.location.href;
		const url = new URL(trimmed, baseUrl);
		if (!['http:', 'https:'].includes(url.protocol)) return value;
		url.username = '';
		url.password = '';
		url.pathname = url.pathname.replace(/(\/api\/plexaccount)\/.*/i, '$1');
		redactParameters(url.searchParams);
		const fragment = url.hash.slice(1);
		const queryStart = fragment.indexOf('?');
		const fragmentPath = queryStart >= 0 ? fragment.slice(0, queryStart + 1) : '';
		const fragmentQuery = queryStart >= 0 ? fragment.slice(queryStart + 1) : fragment;
		if (fragmentQuery.includes('=')) {
			const parameters = new URLSearchParams(fragmentQuery);
			redactParameters(parameters);
			url.hash = `${fragmentPath}${parameters.toString()}`;
		}
		return url.href;
	} catch {
		return value.split(/[?#]/, 1)[0] ?? value;
	}
}

function maskStyleUrls(value: string): string {
	return value.replace(/url\(\s*(['"]?)([^'"\s)]+)\1\s*\)/gi, (_match, quote: string, url: string) => {
		// rrweb resolves CSS fragment references against the document before this hook runs.
		if (/^#[a-zA-Z_][\w:.-]*$/.test(url)) return `url(${quote}${url}${quote})`;
		if (typeof window !== 'undefined' && URL.canParse(url, window.location.href)) {
			const reference = new URL(url, window.location.href);
			if (reference.href === `${window.location.href.split('#', 1)[0]}${reference.hash}` && /^#[a-zA-Z_][\w:.-]*$/.test(reference.hash)) {
				return `url(${quote}${reference.hash}${quote})`;
			}
		}
		return `url(${quote}${redactUrlCredentials(url)}${quote})`;
	});
}

/** Keep local SVG references intact; strip private metadata from navigation and resource URLs. */
export function maskReplayAttribute(name: string, value: string, element?: Element): string {
	const attribute = name.toLowerCase();
	if (attribute === 'style') return maskStyleUrls(value);
	if (element?.namespaceURI === 'http://www.w3.org/2000/svg') {
		if (/^(?:href|xlink:href)$/.test(attribute) && /^#[a-zA-Z_][\w:.-]*$/.test(value)) return value;
	}
	if (plexAccountAttributePatterns.some((pattern) => pattern.test(value))) return '[redacted]';
	if ((attribute === 'name' || attribute === 'aria-label' || attribute === 'title') && hasPlexAccountContext(element)) return '[redacted]';
	if (replayUrlAttributes[attribute] || attribute === 'xlink:href') return redactUrlCredentials(value);
	return value;
}

/** Keep network metadata only, even if the recorder supplies headers or bodies. */
export function maskReplayNetworkRequest(data: CapturedNetworkRequest): CapturedNetworkRequest | null {
	const url = new URL(data.name, window.location.href);
	if (/\/e\/(?:submit|submit-batch|i|s|e|batch|capture|flags|decide|array|static)(?:\/|$)/.test(url.pathname)) return null;
	// Notification destinations may carry secrets in the URL or a custom header value.
	if (/\/api\/integration(?:\/?$|\/(?:apprise|webhooks)(?:\/|$))/i.test(url.pathname)) return null;
	// Even failed account responses may echo a username in unstructured text.
	if (/\/api\/plexaccount(?:\/|$)/i.test(url.pathname)) return null;
	const masked = { ...data, name: redactUrlCredentials(data.name) };
	delete masked.requestHeaders;
	delete masked.responseHeaders;
	delete masked.requestBody;
	delete masked.responseBody;
	return masked;
}

// Session entry, previous page and buffered heatmap points can belong to different routes.
function routeTemplate(value: unknown, router: Router): string | undefined {
	if (typeof value !== 'string') return;
	let path: string;
	if (value.startsWith('/') && !value.startsWith('//')) {
		path = value.split(/[?#]/, 1)[0]!;
	} else {
		if (!URL.canParse(value)) return;
		const url = new URL(value);
		if (url.origin !== window.location.origin) return;
		path = url.pathname;
	}
	const base = router.options.history.base;
	if (base && base !== '/') {
		if (path !== base && !path.startsWith(`${base}/`)) return;
		path = path.slice(base.length) || '/';
	}
	const current = router.currentRoute.value;
	const route = current.path === path && current.matched.length ? current : router.resolve({ path });
	return route.matched.at(-1)?.path;
}

function heatmapByRoute(value: Record<string, unknown>, router: Router): Record<string, unknown[]> {
	const grouped: Record<string, unknown[]> = {};
	for (const [url, points] of Object.entries(value)) {
		const route = routeTemplate(url, router);
		if (!route || !Array.isArray(points)) continue;
		const bucket = grouped[route] ??= [];
		for (const { x, y, target_fixed, type } of points) {
			if (typeof x === 'number' && typeof y === 'number' && /^(click|mousemove|rageclick|deadclick)$/.test(type)) {
				bucket.push({ x, y, target_fixed: target_fixed === true, type });
			}
		}
	}
	return grouped;
}

const routeProperties: Record<string, true> = {
	$current_url: true, $pathname: true, $initial_current_url: true, $initial_pathname: true,
	$session_entry_url: true, $session_entry_pathname: true, $prev_pageview_pathname: true,
};
const profileFlags = {
	has_sonarr_integration: true, has_radarr_integration: true, has_notification_integration: true,
	has_apprise_integration: true, has_webhook_integration: true, has_custom_download_paths: true,
	has_multiple_plex_accounts: true, has_multiple_plex_servers: true, has_music_libraries: true,
	has_photo_libraries: true, has_libraries: true, has_plex_servers: true, has_comparable_libraries: true,
	has_owned_servers: true, has_shared_servers: true,
};
const profileBuckets = {
	plex_server_count_bucket: ['0', '1', '2-5', '6-10', '11+'],
	plex_library_count_bucket: ['0', '1-5', '6-15', '16+'],
	media_item_count_bucket: ['0', '1-999', '1k-9k', '10k-99k', '100k+'],
};
const browserProperties: Record<string, true> = {
	token: true, distinct_id: true, $anon_distinct_id: true, $user_id: true, $device_id: true, $is_identified: true,
	$had_persisted_distinct_id: true, $session_id: true, $window_id: true, $pageview_id: true, $prev_pageview_id: true,
	$process_person_profile: true, $insert_id: true, $time: true, $lib: true, $lib_version: true, $config_defaults: true,
	$app_version: true, build_date: true, runtime_mode: true, platform: true, runtime_identifier: true, release_channel: true,
	runtime_environment: true, $browser: true, $os: true, $device_type: true, $viewport_width: true, $viewport_height: true,
	$device_model: true, $timezone: true, $timezone_offset: true,
	$initial_browser: true, $initial_os: true, $initial_device_type: true, $duration: true, $recording_status: true,
	$event_type: true, $ce_version: true, $copy_type: true, $dead_swipe_direction: true,
};
// PostHog can still attach campaign IDs persisted before save_campaign_params was disabled.
const campaignProperties: Record<string, true> = {
	ph_keyword: true, gad_source: true, mc_cid: true, gclid: true, gclsrc: true, dclid: true, gbraid: true, wbraid: true,
	fbclid: true, msclkid: true, twclid: true, li_fat_id: true, igshid: true, ttclid: true, rdt_cid: true, epik: true,
	qclid: true, sccid: true, sscid: true, oppref: true, bfcid: true, irclid: true, _kx: true,
};

// The SDK also sends a serialized chain, sometimes without an accompanying $elements array.
const structuralChain = /^[a-z][a-z0-9-]*:nth-child="\d+"nth-of-type="\d+"(?:;[a-z][a-z0-9-]*:nth-child="\d+"nth-of-type="\d+")*$/;
const staticControlSelectors: Record<string, true> = {
	'.q-btn': true, '.q-field': true, '.q-toggle': true, '.login-button': true, '.update-button': true,
	'.download-confirmation-actions': true, '[data-cy="navigation-drawer-toggle"]': true, '[data-cy="account-selector-btn"]': true,
	'[data-cy="notifications-button"]': true, '[data-cy="login-submit-button"]': true,
	'[data-cy="download-confirmation-submit"]': true, '[data-cy="download-confirmation-retry"]': true,
};

function structuralElement(element: Record<string, unknown>): Record<string, unknown> {
	const { tag_name, nth_child, nth_of_type, classes } = element;
	const result: Record<string, unknown> = { tag_name, nth_child, nth_of_type };
	if (Array.isArray(classes)) result.classes = classes.filter((name) => staticControlSelectors[`.${name}`] === true);
	const control = element['attr__data-cy'];
	if (typeof control === 'string' && staticControlSelectors[`[data-cy="${control}"]`] === true) result['attr__data-cy'] = control;
	return result;
}

function webVital(metric: Record<string, unknown>): Record<string, unknown> {
	const { name, value, delta, rating, id, navigationType, timestamp, $session_id, $window_id, attribution } = metric;
	const result: Record<string, unknown> = { name, value, delta, rating, id, navigationType, timestamp, $session_id, $window_id };
	// Attribution also includes resource URLs and DOM targets. Retain only performance measurements.
	if (attribution) result.attribution = Object.fromEntries(Object.entries(attribution).filter(([, field]) => typeof field === 'number'));
	return result;
}

function isBrowserMetadata(key: string, name: string): boolean {
	return key.startsWith('utm_') || campaignProperties[key] === true || replayUrlPropertyNames[name] === true
		|| name === 'title' || name === 'host' || name === 'pathname' || name === 'ip'
		|| name.endsWith('url') || name.endsWith('referrer');
}

function sanitizeValue(value: unknown, propertyName: string, applicationEvent = false): unknown {
	if (typeof value === 'string') {
		const normalizedName = normalizedPropertyName(propertyName);
		if (normalizedName === 'exceptionmessage' || normalizedName === 'exceptionstacktraceraw') return redactPersonalText(value);
		return replayUrlPropertyNames[normalizedName] || normalizedName.endsWith('url') || normalizedName.endsWith('referrer')
			? redactUrlCredentials(value)
			: value;
	}
	if (Array.isArray(value)) {
		const normalizedName = normalizedPropertyName(propertyName);
		if (normalizedName === 'exceptionlist') {
			return value.map((item) => {
				if (!item || typeof item !== 'object') return item;
				const record = sanitizeValue(item, '') as Record<string, unknown>;
				return typeof record.value === 'string'
					? { ...record, value: redactPersonalText(record.value) }
					: record;
			});
		}
		return value.map((item) => sanitizeValue(item, propertyName, applicationEvent));
	}
	if (!value || typeof value !== 'object') return value;

	const sanitized: Record<string, unknown> = {};
	for (const [key, child] of Object.entries(value as Record<string, unknown>)) {
		const name = normalizedPropertyName(key);
		if (applicationEvent && (key.startsWith('$') || isBrowserMetadata(key, name))) continue;
		if (isCredentialProperty(key) || plexAccountPropertyNames[name] === true) {
			sanitized[key] = '[redacted]';
			continue;
		}
		sanitized[key] = sanitizeValue(child, key, applicationEvent);
	}
	return sanitized;
}

function isExceptionRecord(value: unknown): value is Record<string, unknown> {
	return !!value && typeof value === 'object' && !Array.isArray(value);
}

function isIgnoredBrowserException(result: CaptureResult): boolean {
	if (result.event !== '$exception') return false;
	const { $exception_message, $exception_list } = result.properties;
	function ignored(message: unknown): boolean {
		if (typeof message !== 'string') return false;
		const trimmed = message.trim();
		return ignoredBrowserExceptionPatterns.some((pattern) => pattern.test(trimmed));
	}
	return ignored($exception_message)
		|| (Array.isArray($exception_list) && $exception_list.some((item) => isExceptionRecord(item) && ignored(item.value)));
}

function safeExceptionType(value: unknown): value is string {
	return typeof value === 'string' && /^(?:[A-Za-z_$][\w$]{0,119})?(?:Error|Exception)$/.test(value);
}

// PostHog CLI injects UUIDs for private source maps and the release that produced them.
function isSymbolId(value: unknown): value is string {
	return typeof value === 'string' && /^[a-f\d]{8}-(?:[a-f\d]{4}-){3}[a-f\d]{12}$/i.test(value);
}

function isSourcePosition(value: unknown): value is number {
	return typeof value === 'number' && Number.isInteger(value) && value >= 0 && value <= 0xFFFFFFFF;
}

function exceptionBasename(value: unknown): string | undefined {
	if (typeof value !== 'string' || !URL.canParse(value, window.location.href)) return;
	const url = new URL(value, window.location.href);
	if (url.origin !== window.location.origin || !/^https?:$/.test(url.protocol)) return;
	const basename = url.pathname.slice(url.pathname.lastIndexOf('/') + 1);
	return /^[\w$-][\w$.-]*\.(?:[cm]?[jt]sx?|vue)$/i.test(basename) ? basename : undefined;
}

function isExceptionFunction(value: unknown): value is string {
	return typeof value === 'string' && value.length <= 128 && /^[A-Za-z_$][\w$]*(?:\.[A-Za-z_$][\w$]*)*$/.test(value);
}

function exceptionFrame(frame: unknown): Record<string, unknown> | undefined {
	if (!isExceptionRecord(frame) || frame.in_app === false) return;
	const filename = exceptionBasename(frame.filename);
	if (!filename) return;
	// Native web frames require a function even for anonymous/minified calls.
	const output: Record<string, unknown> = {
		filename, platform: 'web:javascript', in_app: true, function: isExceptionFunction(frame.function) ? frame.function : '?',
	};
	if (isSymbolId(frame.chunk_id)) output.chunk_id = frame.chunk_id;
	if (isSourcePosition(frame.lineno)) output.lineno = frame.lineno;
	if (isSourcePosition(frame.colno)) output.colno = frame.colno;
	return output;
}

// Only emit fixed descriptions. Browser messages can include property values, URLs and user input.
function exceptionDescription(type: string, message: unknown): string {
	if (typeof message !== 'string') return type;
	if (type === 'TypeError') {
		if (/^Cannot read (?:properties of undefined|property .+ of undefined)/.test(message)) return 'Cannot read property of undefined';
		if (/^Cannot read (?:properties of null|property .+ of null)/.test(message)) return 'Cannot read property of null';
		if (message.endsWith(' is not a function')) return 'Value is not a function';
		if (message === 'Failed to fetch' || message === 'Load failed') return 'Network request failed';
		if (message.startsWith('Failed to fetch dynamically imported module')) return 'Dynamic module import failed';
	}
	if (type === 'ReferenceError' && message.endsWith(' is not defined')) return 'Undefined reference';
	if (type === 'RangeError' && message === 'Maximum call stack size exceeded') return 'Call stack overflow';
	if (type === 'SyntaxError' && message.startsWith('Unexpected token')) return 'Unexpected token';
	if (type === 'DOMException') {
		const name = message.split(':', 1)[0];
		if (name === 'QuotaExceededError' || name === 'AbortError' || name === 'SecurityError' || name === 'NotAllowedError') return name;
	}
	return type;
}

// PostHog represents causes and aggregate members as a flat list linked by mechanism IDs.
function exceptionList(value: unknown[]): Record<string, unknown>[] {
	const list: Record<string, unknown>[] = [];
	for (const exception of value) {
		if (!isExceptionRecord(exception)) continue;
		const { mechanism, stacktrace } = exception;
		const type = safeExceptionType(exception.type) ? exception.type : 'Error';
		const output: Record<string, unknown> = { type, value: exceptionDescription(type, exception.value) };
		if (isExceptionRecord(mechanism)) {
			const safe: Record<string, unknown> = {};
			if (isSourcePosition(mechanism.exception_id)) safe.exception_id = mechanism.exception_id;
			if (isSourcePosition(mechanism.parent_id)) safe.parent_id = mechanism.parent_id;
			if (typeof mechanism.handled === 'boolean') safe.handled = mechanism.handled;
			if (typeof mechanism.synthetic === 'boolean') safe.synthetic = mechanism.synthetic;
			if (mechanism.source === 'cause' || mechanism.source === 'member') safe.source = mechanism.source;
			if (typeof mechanism.type === 'string' && /^(generic|chained|onerror|onunhandledrejection)$/.test(mechanism.type)) safe.type = mechanism.type;
			output.mechanism = safe;
		}
		if (isExceptionRecord(stacktrace) && Array.isArray(stacktrace.frames)) {
			const frames = [];
			for (const frame of stacktrace.frames) {
				const safe = exceptionFrame(frame);
				if (safe) frames.push(safe);
			}
			if (frames.length) output.stacktrace = { type: 'raw', frames };
		}
		list.push(output);
	}
	return list;
}

function safeExceptionProperties(properties: CaptureResult['properties']): CaptureResult['properties'] {
	const output: CaptureResult['properties'] = {};
	if (Array.isArray(properties.$exception_list)) output.$exception_list = exceptionList(properties.$exception_list);
	if (safeExceptionType(properties.$exception_type)) output.$exception_type = properties.$exception_type;
	if (properties.$exception_level === 'error') output.$exception_level = 'error';
	if (isSymbolId(properties.$release_id)) output.$release_id = properties.$release_id;
	const filename = exceptionBasename(properties.$exception_filename);
	if (filename) {
		output.$exception_filename = filename;
		if (isExceptionFunction(properties.$exception_function)) output.$exception_function = properties.$exception_function;
		if (isSourcePosition(properties.$exception_lineno)) output.$exception_lineno = properties.$exception_lineno;
		if (isSourcePosition(properties.$exception_colno)) output.$exception_colno = properties.$exception_colno;
	}
	for (const key of ['stage', 'operation']) {
		const value = properties[key];
		if (typeof value === 'string' && /^[A-Za-z][\w]{0,63}$/.test(value)) output[key] = value;
	}
	for (const key of ['http_status_code', 'http_status', 'status_code']) {
		const value = properties[key];
		if (isSourcePosition(value) && value >= 100 && value <= 599) output[key] = value;
	}
	if (typeof properties.$trace_id === 'string' && /^[a-f\d]{32}$/i.test(properties.$trace_id)) output.$trace_id = properties.$trace_id;
	if (typeof properties.$span_id === 'string' && /^[a-f\d]{16}$/i.test(properties.$span_id)) output.$span_id = properties.$span_id;
	return output;
}

function browserEventProperties(properties: CaptureResult['properties'], router: Router, event: string): CaptureResult['properties'] {
	const isException = event === '$exception';
	const output: CaptureResult['properties'] = isException ? safeExceptionProperties(properties) : {};
	for (const [key, value] of Object.entries(properties)) {
		if (browserProperties[key] === true) {
			if (!isException || typeof value === 'string' || typeof value === 'number' || typeof value === 'boolean') output[key] = value;
		} else if (routeProperties[key] === true) {
			const route = routeTemplate(value, router);
			if (route) output[key] = route;
		} else if (event === '$set' && typeof value === 'boolean' && Object.hasOwn(profileFlags, key)) {
			output[key] = value;
		} else if (event === '$set' && typeof value === 'string' && Object.hasOwn(profileBuckets, key)
			&& profileBuckets[key as keyof typeof profileBuckets].includes(value)) {
			output[key] = value;
		} else if (key === '$set' || key === '$set_once') {
			if (value) output[key] = browserEventProperties(value, router, key);
		} else if (key === '$browser_version' || key === '$initial_browser_version') {
			const major = Number.parseInt(String(value), 10);
			if (Number.isFinite(major)) output[key] = major;
		} else if (isException) {
			continue;
		} else if (key === '$heatmap_data') {
			output[key] = heatmapByRoute(value, router);
		} else if (key === '$elements' && Array.isArray(value)) {
			output[key] = value.map(structuralElement);
		} else if (key === '$elements_chain' && typeof value === 'string' && structuralChain.test(value)) {
			output[key] = value;
		} else if (key === '$element_selectors' && Array.isArray(value)) {
			output[key] = value.filter((selector) => staticControlSelectors[selector] === true);
		} else if (/^\$web_vitals_\w+_event$/.test(key)) {
			output[key] = webVital(value);
		} else if (/^\$(prev_pageview_|dead_click_|dead_swipe_|web_vitals_)/.test(key) && (typeof value === 'number' || typeof value === 'boolean')) {
			output[key] = value;
		} else if (!event.startsWith('$') && !key.startsWith('$')) {
			// Only explicit application events have application-specific properties.
			const name = normalizedPropertyName(key);
			if (isBrowserMetadata(key, name)) continue;
			output[key] = isCredentialProperty(key) || plexAccountPropertyNames[name] === true
				? '[redacted]'
				: sanitizeValue(value, key, true);
		}
	}
	return output;
}

/** Restrict SDK-added context after enrichment, without rewriting recorder data. */
export function sanitizeCapture(result: CaptureResult, router: Router): CaptureResult | null {
	if (isIgnoredBrowserException(result)) return null;
	if (result.event === '$snapshot') {
		const { $snapshot_data, token, ...metadata } = result.properties;
		return {
			...result,
			properties: { ...sanitizeValue(metadata, '') as CaptureResult['properties'], token, $snapshot_data },
			$set: result.$set && sanitizeValue(result.$set, '') as CaptureResult['$set'],
			$set_once: result.$set_once && sanitizeValue(result.$set_once, '') as CaptureResult['$set_once'],
		};
	}
	const properties = browserEventProperties(result.properties, router, result.event);
	properties.$geoip_disable = false;
	return {
		...result,
		properties,
		$set: result.$set && browserEventProperties(result.$set, router, '$set'),
		$set_once: result.$set_once && browserEventProperties(result.$set_once, router, '$set_once'),
	};
}

function featureProfile(): Record<keyof typeof profileFlags, boolean> & Record<keyof typeof profileBuckets, string> {
	const providers = new Set<IntegrationType>();
	for (const item of useIntegrationStore().items) {
		if (item.enabled && item.configured) providers.add(item.type);
	}
	const servers = useServerStore().servers;
	const ownership = new Map<number, boolean>();
	let ownedCount = 0;
	for (const server of servers) {
		if (!server.isEnabled) continue;
		ownership.set(server.id, server.owned);
		if (server.owned) ownedCount++;
	}
	let libraryCount = 0;
	let itemCount = 0;
	const owned = new Set<PlexMediaType>();
	const remote = new Set<PlexMediaType>();
	for (const library of useLibraryStore().libraries) {
		const isOwned = ownership.get(library.plexServerId);
		if (!library.isEnabled || isOwned === undefined) continue;
		(isOwned ? owned : remote).add(library.type);
		libraryCount++;
		itemCount += library.count;
	}
	return {
		has_sonarr_integration: providers.has(IntegrationType.Sonarr),
		has_radarr_integration: providers.has(IntegrationType.Radarr),
		has_notification_integration: providers.has(IntegrationType.Apprise) || providers.has(IntegrationType.Webhook),
		has_apprise_integration: providers.has(IntegrationType.Apprise),
		has_webhook_integration: providers.has(IntegrationType.Webhook),
		has_custom_download_paths: useFolderPathStore().folderPaths.some((path) => !path.isDefault
			&& ![FolderType.DownloadFolder, FolderType.None, FolderType.Unknown].includes(path.folderType)),
		has_multiple_plex_accounts: useAccountStore().accounts.length > 1,
		has_multiple_plex_servers: servers.length > 1,
		has_owned_servers: ownedCount > 0,
		has_shared_servers: ownership.size > ownedCount,
		plex_server_count_bucket: ownership.size < 2 ? String(ownership.size) : ownership.size <= 5 ? '2-5' : ownership.size <= 10 ? '6-10' : '11+',
		plex_library_count_bucket: !libraryCount ? '0' : libraryCount <= 5 ? '1-5' : libraryCount <= 15 ? '6-15' : '16+',
		media_item_count_bucket: !itemCount ? '0' : itemCount < 1000 ? '1-999' : itemCount < 10000 ? '1k-9k' : itemCount < 100000 ? '10k-99k' : '100k+',
		has_music_libraries: owned.has(PlexMediaType.MusicArtist) || remote.has(PlexMediaType.MusicArtist),
		has_photo_libraries: owned.has(PlexMediaType.PhotoAlbum) || remote.has(PlexMediaType.PhotoAlbum),
		has_libraries: owned.size + remote.size > 0,
		has_plex_servers: servers.length > 0,
		has_comparable_libraries: [PlexMediaType.Movie, PlexMediaType.TvShow, PlexMediaType.MusicArtist]
			.some((type) => owned.has(type) && remote.has(type)),
	};
}

function getBackendHostname(baseUrl: string): string | undefined {
	try {
		return new URL(baseUrl).hostname || undefined;
	} catch {
		return undefined;
	}
}

export default defineNuxtPlugin({
	name: 'reaparr-telemetry',
	setup(nuxtApp) {
		let activeIdentity: string | undefined;
		nuxtApp.provide('telemetry', createTelemetry({
			capture: (event, properties) => activeIdentity ? client.capture(event, properties) : undefined,
		}));
		const { publicKey, host, uiHost } = useRuntimeConfig().public.posthog;
		if (!publicKey) return;

		const router = nuxtApp.$router as Router;
		const globalStore = useGlobalStore();
		const settingsStore = useSettingsStore();

		// Even a previously opted-in SDK can request remote configuration at init. Wait for Reaparr first.
		const config: Partial<PostHogConfig> = {
			api_host: host,
			ui_host: uiHost,
			capture_pageview: false,
			capture_exceptions: false,
			capture_performance: { web_vitals: true },
			autocapture: false,
			disable_session_recording: true,
			advanced_disable_feature_flags: true,
			disable_surveys: true,
			disable_surveys_automatic_display: true,
			disable_product_tours: true,
			disable_web_experiments: true,
			disable_conversations: true,
			opt_out_capturing_by_default: true,
			person_profiles: 'identified_only',
			tracing_headers: [],
			disable_capture_url_hashes: false,
			ip: true,
			save_referrer: false,
			save_campaign_params: false,
			rewriteRequestPath: (url) => {
				url.pathname = url.pathname
					.replace(/\/e\/i\/v0\/e\/$/, '/e/submit/')
					.replace(/\/e\/e\/$/, '/e/submit-batch/');
				return url;
			},
			before_send: (result) => activeIdentity ? sanitizeCapture(result, router) : null,
			mask_all_text: true,
			mask_all_element_attributes: true,
			session_recording: {
				// Canvas pixels bypass DOM masking; only the decorative background is safe to capture.
				captureCanvas: { recordCanvas: true, canvasFps: 4, canvasQuality: '0.9' },
				canvasCapture: {
					maskRegionsFn: (canvas) => canvas.classList.contains('vanta-canvas') ? [] : null,
				},
				maskAllInputs: true,
				maskCapturedNetworkRequestFn: maskReplayNetworkRequest,
				maskAttributeFn: maskReplayAttribute,
				recordHeaders: false,
				recordBody: false,
				captureJsonLd: false,
				collectFonts: false,
				inlineStylesheet: true,
				// Quasar's combined stylesheet exceeds rrweb's default 10,000-rule budget.
				inlineStylesheetBudgetRules: 20000,
			},
		};

		function enableCapture(bootstrap: BrowserTelemetryBootstrapDTO): void {
			if (activeIdentity === bootstrap.distinctId) return;
			if (client.__loaded) client.set_config(config);
			else client.init(publicKey, config);
			const identityChanged = client.get_distinct_id() !== bootstrap.distinctId;
			if (identityChanged) client.reset();
			client.unregister('environment');
			client.unregister('release');
			client.unregister('release_version');
			client.register({
				$app_version: bootstrap.releaseVersion,
				build_date: bootstrap.buildDate,
				runtime_mode: bootstrap.runtimeMode,
				platform: bootstrap.platform,
				runtime_identifier: bootstrap.runtimeIdentifier,
				release_channel: bootstrap.releaseChannel,
				runtime_environment: bootstrap.runtimeEnvironment,
				$process_person_profile: true,
				$geoip_disable: false,
			});
			activeIdentity = bootstrap.distinctId;
			client.opt_in_capturing({ captureEventName: false });
			const releaseProperties = { $app_version: bootstrap.releaseVersion, build_date: bootstrap.buildDate };
			if (identityChanged) client.identify(bootstrap.distinctId, releaseProperties);
			else client.setPersonProperties(releaseProperties);
			stopProfileWatch?.();
			stopProfileWatch = watch(() => globalStore.featureProfileReady ? featureProfile() : undefined, (profile, previous) => {
				if (profile && !isEqual(profile, previous)) client.setPersonProperties(profile);
			}, { immediate: true });
			client.set_config(collectorConfig);
			const backendHostname = getBackendHostname(globalStore.config.baseUrl);
			client.set_config({ tracing_headers: backendHostname ? [backendHostname] : [] });
			client.startExceptionAutocapture(exceptionAutocaptureConfig);
			client.startSessionRecording();
			client.capture('$pageview');
		}

		let bootstrapSubscription: Subscription | undefined;
		let stopProfileWatch: (() => void) | undefined;

		function disableCapture(): void {
			bootstrapSubscription?.unsubscribe();
			bootstrapSubscription = undefined;
			if (!activeIdentity) return;
			activeIdentity = undefined;
			stopProfileWatch?.();
			stopProfileWatch = undefined;
			client.opt_out_capturing();
			client.stopSessionRecording();
			client.stopExceptionAutocapture();
			client.set_config({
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
		}

		function refreshBootstrap(): void {
			if (!globalStore.config.baseUrl) return;
			bootstrapSubscription?.unsubscribe();
			bootstrapSubscription = telemetryApi.getBrowserTelemetryBootstrapEndpoint({ handleErrorsLocally: true }).subscribe({
				next: (result) => {
					if (result.isSuccess && result.value?.distinctId) enableCapture(result.value);
					else disableCapture();
				},
				error: disableCapture,
			});
		}

		watch(
			() => globalStore.config.baseUrl,
			(baseUrl) => {
				if (baseUrl) refreshBootstrap();
			},
			{ immediate: true, flush: 'sync' },
		);

		watch(
			() => settingsStore.isTelemetryEnabled,
			(enabled) => {
				if (enabled === false) disableCapture();
				else if (enabled === true && !activeIdentity) refreshBootstrap();
			},
		);

		router.afterEach((to, from, failure) => {
			if (!activeIdentity || failure || to.path === from.path) return;
			client.capture('$pageview');
		});
		nuxtApp.hook('vue:error', (error) => {
			if (activeIdentity) client.captureException(error, { operation: 'Vue' });
		});
	},
});
