<template>
	<div class="server-data">
		<div class="overview">
			<div>
				<small>{{ t('components.server-dialog.tabs.server-data.headers.current-status') }}</small>
				<QStatus
					:value="online"
					:checking="connectionsStore.isAnyConnectionLoadingForServer(plexServer.id) || connectionsStore.isServerInspectionRunning(plexServer.id)"
					:disabled="!plexServer.isEnabled" />
				{{ plexServer.isEnabled ? status(online) : t('general.commands.disabled') }}
			</div>
			<div data-cy="server-location">
				<small>{{ t('components.server-dialog.tabs.server-data.location') }}</small>
				<QSpinner v-if="location === undefined && !masked" />
				<span v-else>{{ masked ? redacted : country }}</span>
				<q-tooltip v-if="!masked && location && (location.city || location.timeZone)" @show.once="telemetry.serverInformationOpened(plexServer.id, 'location')">
					<div>{{ [location.city, country].filter(Boolean).join(', ') }}</div>
					<div v-if="location.timeZone">
						{{ zone }}
					</div>
				</q-tooltip>
			</div>
			<div data-cy="server-route">
				<small>{{ t('components.server-dialog.tabs.server-data.route') }}</small>
				<span :class="{ 'text-warning': displayedConnection?.relay }">{{ routeLabel(displayedConnection) }}</span>
				<q-tooltip v-if="preferred && !masked">
					{{ t('components.server-dialog.tabs.server-data.preferred', { url: preferred.url }) }}
					<span v-if="preferred.latestConnectionStatus?.isSuccessful === false">{{ ` (${status(false)})` }}</span>
				</q-tooltip>
			</div>
		</div>
		<table data-cy="server-information">
			<caption>{{ t('components.server-dialog.tabs.server-data.info') }}</caption>
			<tbody>
				<tr>
					<th scope="row">
						{{ t('components.server-dialog.tabs.server-data.owner') }}
					</th>
					<td>
						{{ owner }}
						<q-chip
							v-if="ownerPass"
							dense
							outline
							:color="passChip.color"
							:label="passChip.value" />
					</td>
				</tr>
				<tr
					v-for="[label, value] in infoRows"
					:key="label">
					<th scope="row">
						{{ label }}
					</th>
					<td>{{ value }}</td>
				</tr>
				<ServerDataDate
					:relative-time="relativeTime"
					:label="t('components.server-dialog.tabs.server-data.headers.created-on')"
					:text="plexServer.createdAt" />
				<tr
					:class="{ 'cursor-pointer': canCopy }"
					:tabindex="canCopy ? 0 : undefined"
					:title="canCopy ? t('components.server-dialog.tabs.server-data.copy') : undefined"
					@click="copyIdentifier"
					@keydown.enter.prevent="copyIdentifier"
					@keydown.space.prevent="copyIdentifier">
					<th scope="row">
						{{ t('components.server-dialog.tabs.server-data.headers.machine-id') }}
					</th>
					<td>{{ masked ? redacted : plexServer.machineIdentifier }}</td>
				</tr>
			</tbody>
		</table>
		<q-list
			bordered
			separator
			class="rounded-borders">
			<q-expansion-item
				group="server-data"
				icon="mdi-earth"
				data-cy="server-data-network"
				@show="telemetry.serverInformationOpened(plexServer.id, 'network')"
				:label="t('components.server-dialog.tabs.server-data.network')">
				<table>
					<tbody>
						<tr
							v-for="[label, value] in networkRows"
							:key="label">
							<th scope="row">
								{{ label }}
							</th>
							<td>{{ value }}</td>
						</tr>
					</tbody>
				</table>
			</q-expansion-item>
			<q-expansion-item
				group="server-data"
				icon="mdi-lan-connect"
				@show="telemetry.serverInformationOpened(plexServer.id, 'availability')"
				:label="t('components.server-dialog.tabs.server-data.availability')">
				<table>
					<tbody>
						<tr>
							<th scope="row">
								{{ t('components.server-dialog.tabs.server-data.presence') }}
							</th>
							<td>{{ status(plexServer.presence) }}</td>
						</tr>
						<ServerDataDate
							time
							:relative-time="relativeTime"
							:label="t('components.server-dialog.tabs.server-data.headers.last-seen-at')"
							:text="plexServer.lastSeenAt" />
						<tr>
							<th scope="row">
								{{ t('components.server-dialog.tabs.server-data.reachable') }}
							</th>
							<td>{{ `${reachable} / ${connections.length}` }}</td>
						</tr>
						<ServerDataDate
							time
							:relative-time="relativeTime"
							:label="t('components.server-dialog.tabs.server-data.checked')"
							:text="check?.lastChecked" />
						<tr>
							<th scope="row">
								{{ t('components.server-dialog.tabs.server-data.paused') }}
							</th>
							<td>{{ yesNo(plexServer.isDownloadsPausedByUser) }}</td>
						</tr>
					</tbody>
				</table>
			</q-expansion-item>
			<q-expansion-item
				group="server-data"
				icon="mdi-account-multiple"
				data-cy="server-data-accounts"
				:label="t('components.server-dialog.tabs.server-data.accounts')"
				@before-show="showHistory = true">
				<p
					v-if="!accounts.length"
					class="q-px-md q-pb-md q-mb-none">
					{{ accountStore.accountsLoaded ? t('components.server-dialog.tabs.server-data.no-accounts') : t('general.commands.unknown') }}
				</p>
				<table v-else>
					<caption>{{ t('components.server-dialog.tabs.server-data.access-since') }}</caption>
					<tbody>
						<ServerDataDate
							v-for="account in accounts"
							:key="account.id"
							:relative-time="relativeTime"
							time
							:label="accountStore.getAccountDisplayName(account.id)"
							:text="accessSince.get(account.id)?.since">
							<small
								class="account-pass"
								:class="`text-${account.pass.color}`">
								{{ account.pass.value }}
							</small>
							<small data-cy="remote-coverage">{{ account.coverage }}</small>
						</ServerDataDate>
					</tbody>
				</table>
			</q-expansion-item>
			<q-expansion-item
				group="server-data"
				icon="mdi-shield-check-outline"
				data-cy="server-data-capabilities"
				@show="telemetry.serverInformationOpened(plexServer.id, 'capabilities')"
				:label="t('components.server-dialog.tabs.server-data.capabilities')">
				<QSpinner
					v-if="capabilities === undefined"
					class="q-ml-md q-mb-md" />
				<table v-else-if="capabilities">
					<tbody>
						<tr
							v-for="[label, value, cy] in capabilityRows"
							:key="label">
							<th scope="row">
								{{ label }}
							</th>
							<td :data-cy="cy">
								{{ value }}
							</td>
						</tr>
						<ServerDataDate
							time
							:relative-time="relativeTime"
							cy="server-capabilities-updated"
							:label="t('components.server-dialog.tabs.server-data.last-updated')"
							:text="capabilities.updatedAt" />
					</tbody>
				</table>
				<QAlert
					v-else-if="plexServer.isEnabled && online === false"
					type="warning"
					class="offline-warning">
					{{ t('components.server-dialog.tabs.server-data.offline-details') }}
				</QAlert>
				<p
					v-else
					class="q-px-md q-pb-md q-mb-none">
					{{ t('components.server-dialog.tabs.server-data.unavailable') }}
				</p>
			</q-expansion-item>
			<q-expansion-item
				group="server-data"
				icon="mdi-network-outline"
				:label="t('components.server-dialog.tabs.server-data.advanced')">
				<table>
					<tbody>
						<tr
							v-for="[label, value] in advancedRows"
							:key="label">
							<th scope="row">
								{{ label }}
							</th>
							<td>{{ value }}</td>
						</tr>
					</tbody>
				</table>
			</q-expansion-item>
		</q-list>
	</div>
</template>

<script setup lang="ts">
import { get, set, useClipboard, useNow } from '@vueuse/core';
import { useSubscription } from '@vueuse/rxjs';
import { TZDate } from '@date-fns/tz';
import { format, formatDistanceStrict } from 'date-fns';
import { de, enUS, fr, pl } from 'date-fns/locale';
import { showErrorNotification, showSuccessNotification } from '@composables';
import { PlexAccessState, PlexSubscriptionStatus, type PlexServerCapabilitiesDTO, type PlexServerConnectionDTO, type PlexServerDTO, type PlexServerLocationDTO } from '@dto';
import { useAccountStore, useLibraryAccessTimelineStore, useServerConnectionStore, useServerStore, useSettingsStore } from '@store';

const props = defineProps<{ plexServer: PlexServerDTO }>();
const { t, locale } = useI18n();
const serverStore = useServerStore();
const telemetry = useTelemetry();
const connectionsStore = useServerConnectionStore();
const settings = useSettingsStore();
const { copy } = useClipboard({ legacy: true });
const redacted = '••••';
const accountStore = useAccountStore();
const { getSubscriptionPassChip } = usePlexSubscriptionDisplay();
const history = useLibraryAccessTimelineStore();
const showHistory = ref(false);
const accessSince = computed(() => {
	const active = new Map<number, { since: string; libraries: Set<number> }>();
	const events = history.timeline.events.filter((event) => event.plexServerId === props.plexServer.id);
	events.sort((a, b) => Date.parse(a.createdAt) - Date.parse(b.createdAt) || a.id - b.id);
	// A library can be revoked while another keeps the account's server access uninterrupted.
	for (const { plexAccountId, plexLibraryId, state, createdAt } of events) {
		if (plexLibraryId == null) continue;
		const access = active.get(plexAccountId);
		if (state === PlexAccessState.Granted) {
			if (access) access.libraries.add(plexLibraryId);
			else active.set(plexAccountId, { since: createdAt, libraries: new Set([plexLibraryId]) });
		} else if (state === PlexAccessState.Revoked && access) {
			access.libraries.delete(plexLibraryId);
			if (!access.libraries.size) active.delete(plexAccountId);
		}
	}
	return active;
});
const location = ref<PlexServerLocationDTO | null>();
const capabilities = ref<PlexServerCapabilitiesDTO | null>();
const ownerAccount = computed(() => {
	const { ownerId } = props.plexServer;
	return ownerId > 0 ? accountStore.accounts.find((account) => account.plexId === ownerId) : undefined;
});
const ownerPass = computed(() => {
	const subscription = get(ownerAccount)?.subscriptionStatus;
	if (subscription === PlexSubscriptionStatus.PlexPass) return true;
	if (subscription === PlexSubscriptionStatus.None || subscription === PlexSubscriptionStatus.RemoteWatchPass) return false;
	return get(capabilities)?.ownerHasPlexPass;
});
const accounts = computed(() => accountStore.accounts
	.filter((account) => account.plexServerAccess.includes(props.plexServer.id))
	.map(({ id, subscriptionStatus }) => ({
		id,
		pass: getSubscriptionPassChip(subscriptionStatus),
		coverage: remoteCoverage(subscriptionStatus),
	})));
watch(() => get(showHistory) && get(accounts).length > 0, () => {
	if (!history.isLoading) useSubscription(history.refreshTimeline().subscribe());
}, { once: true });

function remoteCoverage(subscription: PlexSubscriptionStatus) {
	const serverPass = get(ownerPass);
	if (serverPass) return t('components.server-dialog.tabs.server-data.covered-server');
	if (subscription === PlexSubscriptionStatus.PlexPass || subscription === PlexSubscriptionStatus.RemoteWatchPass)
		return t('components.server-dialog.tabs.server-data.covered-account');
	if (serverPass === false && subscription === PlexSubscriptionStatus.None)
		return t('components.server-dialog.tabs.server-data.pass-required');
	return t('components.server-dialog.tabs.server-data.coverage-unknown');
}

const masked = computed(() => settings.shouldMaskServerNames);
const canCopy = computed(() => !get(masked) && !!props.plexServer.machineIdentifier);
const connections = computed(() => connectionsStore.getServerConnectionsByServerId(props.plexServer.id));
const online = computed(() => serverStore.getServerStatus(props.plexServer.id));
const reachable = computed(() => get(connections).reduce((count, c) => c.latestConnectionStatus?.isSuccessful ? count + 1 : count, 0));
const preferred = computed(() => get(connections).find((c) => c.id === props.plexServer.preferredConnectionId));
// The overview shows the saved preference even when downloads must use another route.
const downloadConnection = computed(() => {
	const preference = get(preferred);
	if (preference?.latestConnectionStatus?.isSuccessful) return preference;
	return get(connections).find((c) => c.chosenConnection && c.latestConnectionStatus?.isSuccessful);
});
const displayedConnection = computed(() => get(preferred) ?? get(downloadConnection));
const check = computed(() => {
	const chosen = get(downloadConnection)?.latestConnectionStatus;
	if (chosen) return chosen;
	let latest;
	for (const { latestConnectionStatus: current } of get(connections)) {
		if (current && (!latest || Date.parse(current.lastChecked) > Date.parse(latest.lastChecked))) latest = current;
	}
	return latest;
});
function routeLabel(c?: PlexServerConnectionDTO) {
	if (!c) return '—';
	if (c.relay) return t('components.server-dialog.tabs.server-data.relay');
	return c.local ? t('components.server-dialog.tabs.server-data.local') : t('components.server-dialog.tabs.server-data.direct');
}
const protocol = computed(() => {
	const c = get(downloadConnection);
	return c ? [c.protocol.toUpperCase(), c.iPv4 && 'IPv4', c.iPv6 && 'IPv6'].filter(Boolean).join(' · ') : '—';
});
const country = computed(() => {
	const code = get(location)?.countryCode?.trim().toUpperCase();
	if (!code || !/^[A-Z]{2}$/.test(code)) return t('general.commands.unknown');
	const flag = String.fromCodePoint(...Array.from(code, (letter) => letter.charCodeAt(0) + 127397));
	return `${flag} ${new Intl.DisplayNames(get(locale), { type: 'region' }).of(code)}`;
});
const now = useNow({ interval: 1000 });
const locales = { 'en-US': enUS, 'de-DE': de, 'fr-FR': fr, 'pl-PL': pl };
function relativeTime(text: string) {
	return formatDistanceStrict(new Date(text), get(now), { addSuffix: true, locale: locales[get(locale)] });
}
const zoneName = computed(() => get(location)?.timeZone || 'UTC');
const serverTime = computed(() => new TZDate(get(now).getTime(), get(zoneName)));
const zone = computed(() => `${get(zoneName)} (UTC${format(get(serverTime), 'xxx')})`);
const owner = computed(() => {
	if (get(masked)) return redacted;
	const { ownerId, plexServerOwnerUsername } = props.plexServer;
	return settings.displayName('account', get(ownerAccount)?.id ?? ownerId, plexServerOwnerUsername || '—');
});
const passChip = computed(() => getSubscriptionPassChip(PlexSubscriptionStatus.PlexPass));
const infoRows = computed(() => {
	const server = props.plexServer;
	const hasPass = get(ownerPass);
	const unknown = t('general.commands.unknown');
	return [
		[t('components.server-dialog.tabs.server-data.personal-pass'), hasPass == null ? unknown : yesNo(!hasPass)],
		[t('components.server-dialog.tabs.server-data.headers.device'), server.device || '—'],
		[t('components.server-dialog.tabs.server-data.headers.platform'), [server.platform, server.platformVersion].filter(Boolean).join(' ') || '—'],
		[t('components.server-dialog.tabs.server-data.headers.plex-version'), [server.product, server.productVersion].filter(Boolean).join(' ') || '—'],
	];
});
const networkRows = computed(() => [
	[t('components.server-dialog.tabs.server-data.ip'), get(masked) ? redacted : props.plexServer.publicAddress || '—'],
	[t('components.server-dialog.tabs.server-data.city'), get(masked) ? redacted : get(location)?.city || '—'],
	[t('components.server-dialog.tabs.server-data.zone'), get(masked) ? redacted : get(zone)],
	[t('components.server-dialog.tabs.server-data.local-time'), get(masked) ? redacted : format(get(serverTime), settings.dateTimeSettings.timeFormat)],
	[t('components.server-dialog.tabs.server-data.protocol'), get(protocol)],
	[t('components.server-dialog.tabs.server-data.port'), get(downloadConnection)?.port ?? '—'],
	[t('components.server-dialog.tabs.server-data.https'), yesNo(props.plexServer.httpsRequired)],
]);
const advancedRows = computed(() => [
	[t('components.server-dialog.tabs.server-data.dns'), yesNo(props.plexServer.dnsRebindingProtection)],
	[t('components.server-dialog.tabs.server-data.nat'), yesNo(props.plexServer.natLoopbackSupported)],
	[t('components.server-dialog.tabs.server-data.matches'), yesNo(props.plexServer.publicAddressMatches)],
	[t('components.server-dialog.tabs.server-data.relay'), yesNo(props.plexServer.relay)],
	[t('components.server-dialog.tabs.server-data.services'), props.plexServer.provides || '—'],
]);
const capabilityRows = computed(() => {
	const c = get(capabilities);
	if (!c) return [];
	return [
		[t('components.server-dialog.tabs.server-data.download-route'), routeLabel(get(downloadConnection))],
		[t('components.server-dialog.tabs.server-data.plex-sync'), yesNo(c.allowSync, t('general.commands.unknown')), 'server-plex-sync'],
		[t('components.server-dialog.tabs.server-data.video'), yesNo(c.video)],
		[t('components.server-dialog.tabs.server-data.audio'), yesNo(c.audio)],
		[t('components.server-dialog.tabs.server-data.subtitles'), yesNo(c.subtitles)],
		[t('components.server-dialog.tabs.server-data.offline-transcode'), yesNo(c.offline)],
		[t('components.server-dialog.tabs.server-data.active'), c.activeVideoTranscodes ?? '—'],
		[t('components.server-dialog.tabs.server-data.resolutions'), c.resolutions || '—'],
		[t('components.server-dialog.tabs.server-data.bitrates'), c.bitrates || '—'],
		[t('components.server-dialog.tabs.server-data.delete'), yesNo(c.allowMediaDeletion)],
		[t('components.server-dialog.tabs.server-data.sharing'), yesNo(c.allowSharing)],
		[t('components.server-dialog.tabs.server-data.read-only'), yesNo(c.readOnlyLibraries)],
	];
});

function yesNo(value?: boolean | null, missing = '—') {
	if (value == null) return missing;
	return value ? t('components.server-dialog.tabs.server-data.yes') : t('components.server-dialog.tabs.server-data.no');
}
function status(value: boolean | null) {
	if (value === null) return t('general.commands.unknown');
	return value ? t('components.server-dialog.tabs.server-data.online') : t('components.server-dialog.tabs.server-data.offline');
}
async function copyIdentifier() {
	if (!get(canCopy)) return;
	try {
		await copy(props.plexServer.machineIdentifier);
		showSuccessNotification(t('components.server-dialog.tabs.server-data.copied'));
	} catch {
		showErrorNotification(t('components.server-dialog.tabs.server-data.copy-error'));
	}
}

onMounted(() => telemetry.featureExposed('server_information'));
if (!get(masked)) {
	useSubscription(serverStore.getServerLocation(props.plexServer.id).subscribe((result) => {
		set(location, result.isSuccess ? result.value ?? null : null);
	}));
}
if (props.plexServer.isEnabled) {
	// A successful live response always wins, even if the cached request finishes last.
	useSubscription(serverStore.getServerCapabilities(props.plexServer.id, true).subscribe((result) => {
		if (get(capabilities) === undefined) set(capabilities, result.isSuccess ? result.value ?? null : null);
	}));
	if (get(online)) refreshCapabilities();
	else {
		reportCompatibility(null);
		watch(() => get(online) === true, refreshCapabilities, { once: true });
	}
} else {
	set(capabilities, null);
}

function reportCompatibility(live: PlexServerCapabilitiesDTO | null, durationMs?: number) {
	const route = get(downloadConnection);
	const preference = get(preferred);
	telemetry.serverCompatibilityObserved(props.plexServer, route, get(connections).length, get(reachable),
		!!preference && !!route && preference.id !== route.id, get(ownerPass), live, durationMs);
}

function refreshCapabilities() {
	const started = performance.now();
	const serverId = props.plexServer.id;
	useSubscription(serverStore.getServerCapabilities(serverId).subscribe((result) => {
		if (props.plexServer.id !== serverId) return;
		const live = result.isSuccess ? result.value ?? null : null;
		if (live) set(capabilities, live);
		reportCompatibility(live, performance.now() - started);
	}));
}
</script>

<style scoped lang="scss">
.server-data, .overview {
  display: grid;
  gap: 0.8rem;
  min-width: 0;
  overflow-wrap: anywhere;
}

.overview {
  grid-template-columns: repeat(auto-fit, minmax(min(100%, 9rem), 1fr));
  font-weight: 600;
  font-size: 1.05rem;
}

.overview > div {
  border: 1px solid rgb(128 128 128 / 35%);
  border-radius: 0.5rem;
  padding: 0.9rem;
  min-width: 0;
}

table {
  width: 100%;
  table-layout: fixed;
  border-collapse: collapse;
}

caption, tr > :deep(th), tr > :deep(td) {
  padding: 0.4rem 1rem;
  text-align: start;
}

caption { font-weight: 600; }

.offline-warning { font-size: inherit; }

tr > :deep(th), tr > :deep(td) { border-bottom: 1px solid rgb(128 128 128 / 25%); }
tr > :deep(th) { width: 40%; font-weight: 500; }
tr > :deep(td) { text-align: end; }

.overview small, tr > :deep(th) {
  opacity: 0.76;
}

.account-pass { display: block; }

.overview small {
  display: block;
  margin-bottom: 0.3rem;
  font-size: 0.8rem;
  font-weight: 500;
}

tr.cursor-pointer:is(:hover, :focus-visible) { background: rgb(128 128 128 / 12%); }
</style>
