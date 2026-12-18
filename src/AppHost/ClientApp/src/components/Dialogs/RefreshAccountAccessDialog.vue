<template>
	<QCardDialog
		persistent
		full-height
		:name="DialogType.RefreshAccountAccessDialog"
		:cy="DialogType.RefreshAccountAccessDialog"
		:type="target"
		@opened="onOpened"
		@closed="onClosed">
		<template #title>
			<QText
				align="center"
				size="h4"
				:value="'Plex Account Access Report'" />
		</template>
		<template
			v-if="refreshRapports.length"
			#top-row>
			<q-separator />
			<q-tabs
				v-model="tab"
				dense
				class="text-grey ph-no-capture"
				active-color="primary"
				indicator-color="primary"
				align="justify"
				narrow-indicator>
				<q-tab
					v-for="plexAccount in plexAccessNodes"
					:key="plexAccount.plexAccountId"
					:data-cy="`refresh-account-access-tab-${plexAccount.plexAccountId}`"
					:name="plexAccount.plexAccountId"
					:label="settingsStore.displayName('account', plexAccount.plexAccountId, plexAccount.plexAccountName)" />
			</q-tabs>
			<q-separator />
		</template>
		<template #default>
			<div
				v-if="accountStore.pendingAccessRefresh"
				class="column flex-center full-height text-center"
				role="status"
				data-cy="refresh-account-access-loading">
				<QSpinnerDots
					class="q-mb-sm"
					color="primary"
					size="40px"
					aria-hidden="true" />
				{{ t('components.refresh-account-access-dialog.loading') }}
			</div>
			<div
				v-else-if="failure"
				class="q-pa-md text-center"
				role="alert"
				data-cy="refresh-account-access-error">
				{{ refreshRapports.length ? t('components.refresh-account-access-dialog.partial') : t('components.refresh-account-access-dialog.failed') }}
				<div v-if="failure.statusCode === 999">
					{{ t('components.refresh-account-access-dialog.connection-error') }}
				</div>
				<div v-else-if="failure.statusCode >= 400">
					{{ t('components.refresh-account-access-dialog.http-status', { code: failure.statusCode }) }}
				</div>
				<div
					v-for="message in errorMessages"
					:key="message"
					class="access-refresh-error">
					{{ message }}
				</div>
			</div>
			<div
				v-else-if="!refreshRapports.length"
				class="q-pa-md text-center"
				role="status"
				data-cy="refresh-account-access-empty">
				{{ t('components.refresh-account-access-dialog.empty') }}
			</div>
			<q-tab-panels
				v-if="refreshRapports.length"
				v-model="tab"
				animated>
				<q-tab-panel
					v-for="plexAccount in plexAccessNodes"
					:key="plexAccount.plexAccountId"
					:name="plexAccount.plexAccountId">
					<q-tree
						v-model:expanded="expanded"
						:nodes="plexAccount.servers"
						:node-key="'id' as keyof IAccessNode"
						dense
						:data-cy="`refresh-account-access-tree-${plexAccount.plexAccountId}`"
						default-expand-all>
						<template #default-header="{ node }: { node: IAccessNode }">
							<QRow
								class="access-dialog-node-row q-mr-lg"
								:cy="`access-row-${node.id}`"
								align="center"
								justify="between">
								<QCol cols="auto">
									<QIconTooltip
										:value="node.state"
										:options="options" />
									<AccessReportServerStatus
										v-if="node.isServer"
										:server-id="node.plexServerId"
										:status="node.status"
										:last-seen-at="node.lastSeenAt" />
									<QMediaTypeIcon
										v-else
										class="q-mx-sm"
										:media-type="node.libraryType" />
								</QCol>
								<!-- Row Title -->
								<QCol class="access-dialog-title-col">
									<QText
										:bold="node.isServer? 'bold' : 'regular'"
										class="access-dialog-title q-ml-sm q-mt-auto"
										:value="node.isServer ? settingsStore.displayName('server', node.plexServerId, node.name) : settingsStore.displayName('library', node.plexLibraryId, node.name)"
										size="body2"
										:cy="`access-dialog-title-${node.id}`" />
								</QCol>
							</QRow>
						</template>
						<template #default-body="{ node }: { node: IAccessNode }">
							<QRow
								v-if="node.isServer && node.status === 'disabled'"
								:full-width="false"
								class="q-ml-lg">
								<QCol>
									<QText
										:cy="`access-dialog-server-disabled-text-${node.plexServerId}`"
										:value="t('components.refresh-account-access-dialog.disabled')" />
								</QCol>
							</QRow>
							<QRow
								v-else-if="node.isServer && node.status === 'checking'"
								:full-width="false"
								class="q-ml-lg">
								<QCol>
									<QText :value="t('components.refresh-account-access-dialog.checking')" />
								</QCol>
							</QRow>
							<QRow
								v-else-if="node.isServer && node.status === 'offline'"
								:full-width="false"
								class="q-ml-lg">
								<QCol>
									<QText
										:cy="`access-dialog-server-offline-text-${node.plexServerId}`"
										:value="$t('components.refresh-account-access-dialog.offline-server-message')" />
								</QCol>
							</QRow>
							<QRow
								v-else-if="node.isServer && node.status === 'failed'"
								:full-width="false"
								class="q-ml-lg">
								<QCol>
									<QText
										:cy="`access-dialog-library-refresh-failed-text-${node.plexServerId}`"
										:value="$t('components.refresh-account-access-dialog.library-refresh-failed')" />
								</QCol>
							</QRow>
						</template>
					</q-tree>
				</q-tab-panel>
			</q-tab-panels>
		</template>
		<!-- Actions -->
		<template #actions="{ close }">
			<QRow
				justify="end"
				gutter="sm">
				<QCol
					v-if="failure"
					cols="auto">
					<BaseButton
						cy="refresh-account-access-retry"
						icon="mdi-refresh"
						:label="t('components.refresh-account-access-dialog.retry')"
						@click="refresh" />
				</QCol>
				<QCol cols="auto">
					<HideButton
						cy="refresh-account-access-dialog-hide-btn"
						@click="close" />
				</QCol>
			</QRow>
		</template>
	</QCardDialog>
</template>

<script setup lang="ts">
import { get, set } from '@vueuse/core';
import { useSubscription } from '@vueuse/rxjs';
import { PlexAccessState } from '@dto';
import type { BaseResultDTO, PlexServerAccessRapportDTO, RefreshPlexAccountAccessRapportDTO, PlexMediaType } from '@dto';
import { DialogType } from '@enums';
import type { AccessReportStatus, QIconTooltipData } from '@interfaces';
import { sortBy } from 'lodash-es';
import { type AccessRefreshTarget, useAccountStore, useDialogStore, useLibraryStore, useServerConnectionStore, useServerStore, useSettingsStore } from '@store';

interface IAccessRow {
	id: string;
	name: string;
	plexServerId: number;
	state: PlexAccessState;
}
type LibraryNode = IAccessRow & { isServer: false; plexLibraryId: number; libraryType?: PlexMediaType };
type ServerNode = IAccessRow & {
	isServer: true;
	status: AccessReportStatus;
	lastSeenAt?: string;
	children: LibraryNode[];
};
type IAccessNode = ServerNode | LibraryNode;
interface IPlexAccountAccessRapportNode {
	plexAccountId: number;
	plexAccountName: string;
	servers: ServerNode[];
}

const target = shallowRef<AccessRefreshTarget | null>(null);
const failure = shallowRef<BaseResultDTO | null>(null);
let hiddenWhileRefreshing = false;
const refreshRapports = shallowRef<RefreshPlexAccountAccessRapportDTO[]>([]);
const expanded = ref<string[]>([]);
const tab = ref(0);

const { t } = useI18n();
const accountStore = useAccountStore();
const dialogStore = useDialogStore();
const libraryStore = useLibraryStore();
const serverStore = useServerStore();
const connectionStore = useServerConnectionStore();
const settingsStore = useSettingsStore();

const errorMessages = computed(() => {
	const result = get(failure);
	if (!result || result.statusCode === 999) return [];
	if (settingsStore.shouldMaskAccountNames || settingsStore.shouldMaskServerNames || settingsStore.shouldMaskLibraryNames) {
		return [t('components.refresh-account-access-dialog.masked-error')];
	}
	const messages = result.errors?.flatMap((error) => [error.message, ...error.reasons.map((reason) => reason.message)]);
	return [...new Set(messages?.filter(Boolean))];
});

function serverDetails(row: PlexServerAccessRapportDTO): { status: AccessReportStatus; lastSeenAt?: string } {
	const server = serverStore.getServer(row.plexServerId);
	const lastSeenAt = server?.lastSeenAt;
	if (server?.isEnabled === false) return { status: 'disabled', lastSeenAt };
	if (row.isServerOffline) return { status: 'offline', lastSeenAt };
	if (row.libraryRefreshFailed) return { status: 'failed', lastSeenAt };
	if (!server || row.state === PlexAccessState.Revoked || row.state === PlexAccessState.Unknown) {
		return { status: 'unchecked', lastSeenAt };
	}
	if (row.libraryAccess.length) return { status: 'online', lastSeenAt };
	if (connectionStore.isAnyConnectionLoadingForServer(row.plexServerId) || connectionStore.isServerInspectionRunning(row.plexServerId)) {
		return { status: 'checking', lastSeenAt };
	}
	const connectionStatus = serverStore.getServerStatus(row.plexServerId);
	if (connectionStatus === null) return { status: 'unchecked', lastSeenAt };
	return { status: connectionStatus ? 'online' : 'offline', lastSeenAt };
}

const plexAccessNodes = computed((): IPlexAccountAccessRapportNode[] => {
	return get(refreshRapports).map((rapport) => {
		const servers = rapport.access.map((x): ServerNode => ({
			id: `server-${x.plexServerId}`,
			plexServerId: x.plexServerId,
			state: x.state,
			...serverDetails(x),
			name: x.plexServerName,
			isServer: true,
			children: sortBy(x.libraryAccess.map((y): LibraryNode => {
				return {
					id: `server-${x.plexServerId}-lib-${y.plexLibraryId}`,
					plexLibraryId: y.plexLibraryId,
					libraryType: libraryStore.getLibrary(y.plexLibraryId)?.type,
					name: y.plexLibraryName,
					plexServerId: y.plexServerId,
					state: y.state,
					isServer: false,
				};
			}),
			// Sort first by state and then by title
			(x) => sortState(x), (x) => x.name.toLowerCase()),
		}));

		return {
			plexAccountId: rapport.plexAccountId,
			plexAccountName: rapport.plexAccountName,
			servers: sortBy(servers, (x) => x.status !== 'offline', (x) => sortState(x), (x) => x.name.toLowerCase()),
		};
	});
});
const options = computed((): QIconTooltipData[] =>
	[{
		value: PlexAccessState.Granted,
		icon: 'mdi-timeline-plus-outline',
		tooltip: t('components.refresh-account-access-dialog.access.granted'),
		color: 'positive',
	},
	{
		value: PlexAccessState.Revoked,
		icon: 'mdi-timeline-alert-outline',
		tooltip: t('components.refresh-account-access-dialog.access.revoked'),
		color: 'negative',
	},
	{
		value: PlexAccessState.Updated,
		icon: 'mdi-timeline-check-outline',
		tooltip: t('components.refresh-account-access-dialog.access.updated'),
		color: 'grey',
	},
	{
		value: PlexAccessState.Unknown,
		icon: 'mdi-timeline-question-outline',
		tooltip: t('components.refresh-account-access-dialog.access.unknown'),
		color: 'warning',
	},
	]);

function sortState(x: IAccessNode): number {
	switch (x.state) {
		case PlexAccessState.Granted:
			return 0;
		case PlexAccessState.Revoked:
			return 1;
		case PlexAccessState.Updated:
			return 2;
		case PlexAccessState.Unknown:
			return 3;
		default:
			return 10;
	}
}
function onOpened(data: AccessRefreshTarget | null) {
	if (hiddenWhileRefreshing) {
		hiddenWhileRefreshing = false;
		return;
	}
	set(target, data);
	refresh();
}
function refresh() {
	const current = get(target);
	if (!current || accountStore.pendingAccessRefresh) return;

	resetReport();
	useSubscription(accountStore.refreshAccess(current).subscribe({
		next: (result) => {
			if (!result.isSuccess) set(failure, result);
			set(refreshRapports, result.value ?? []);
			set(tab, result.value?.[0]?.plexAccountId ?? 0);
			if (hiddenWhileRefreshing) dialogStore.openRefreshPlexAccountAccessDialog(current);
		},
		error: () => {
			set(failure, { isSuccess: false, statusCode: 999, errors: [], successes: [] });
			if (hiddenWhileRefreshing) dialogStore.openRefreshPlexAccountAccessDialog(current);
		},
	}));
}
function onClosed() {
	if (accountStore.pendingAccessRefresh) {
		hiddenWhileRefreshing = true;
		return;
	}
	set(target, null);
	resetReport();
}
function resetReport() {
	set(refreshRapports, []);
	set(expanded, []);
	set(failure, null);
	set(tab, 0);
}
</script>

<style lang="scss">
.access-refresh-error {
  overflow-wrap: anywhere;
}

@media (max-width: $breakpoint-sm-max) {
  .access-dialog-title-col {
    min-width: 0;
  }

  .access-dialog-title {
    min-width: 0;
    overflow-wrap: anywhere;
    word-break: break-word;
  }
}
</style>
