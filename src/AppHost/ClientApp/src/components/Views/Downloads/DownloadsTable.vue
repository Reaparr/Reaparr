<template>
	<q-expansion-item
		v-model="isExpanded"
		default-opened
		hide-expand-icon
		class="downloads-table background-sm q-ma-md">
		<template #header>
			<QRow
				align="center"
				class="download-server-header full-width"
				:class="{
					'download-server-header--selected': selectedIds.length,
					'download-server-header--waiting': plexServer.downloadScheduleStatus?.isAllowed === false,
				}">
				<div
					v-if="selectedIds.length"
					class="download-server-header__selection">
					<DeleteButton
						cy="delete-selected-downloads"
						:label="t('pages.downloads.delete-selected')"
						@click.stop="$emit('delete-selected', plexServer.id, selectedIds)" />
				</div>
				<!-- Download Server Title -->
				<div class="download-server-header__title">
					<div class="download-server-header__name row items-center no-wrap">
						<QStatus :value="serverConnectionStore.isServerConnected(plexServer.id)" />
						<span
							class="title q-ml-md ellipsis"
							:class="{ 'inaccessible-item-text': !accountStore.getHasAccountServerAccess(plexServer.id) }">
							{{ serverStore.getServerName(plexServer.id) }}
						</span>
					</div>
					<ServerQueueSummary
						:server-id="plexServer.id"
						:compact="!$q.screen.lt.md" />
				</div>
				<QCol
					cols="auto"
					class="download-server-header__actions q-py-none q-ml-auto">
					<QRow
						align="center"
						justify="end"
						class="download-server-header__buttons">
						<!-- Pause / Resume Downloads -->
						<QCol cols="auto">
							<ServerDownloadStatus
								:disabled="!plexServer.isEnabled"
								:plex-server-id="plexServer.id"
								:is-downloads-paused-by-user="plexServer.isDownloadsPausedByUser"
								:download-schedule-status="plexServer.downloadScheduleStatus" />
						</QCol>
						<!-- Clean Download Tasks -->
						<QCol cols="auto">
							<IconButton
								cy="clear-completed-by-server-button"
								icon="mdi-notification-clear-all"
								:tooltip-text="t('components.downloads-table.clear-completed.button')"
								:aria-label="t('components.downloads-table.clear-completed.button')"
								:disabled="!hasCompletedDownloads || clearCompletedLoading"
								@click.stop="openClearCompletedDialog" />
						</QCol>
						<!-- Toggle Expansion button -->
						<QCol cols="auto">
							<IconButton
								cy="toggle-download-table-button"
								:icon="isExpanded ? 'mdi-chevron-up' : 'mdi-chevron-down'"
								:aria-label="getToggleServerLabel(serverStore.getServerName(plexServer.id))"
								@click.stop="toggleExpanded" />
						</QCol>
					</QRow>
				</QCol>
			</QRow>
		</template>
		<template #default>
			<div
				v-if="!$q.screen.lt.md"
				class="download-table-desktop">
				<!-- Download Table Per Server -->
				<QTreeTable
					:nodes="nodes"
					:columns="getDownloadTableColumns"
					:selection-keys="downloadStore.getSelectedDownloadTasks(plexServer.id)"
					@selected="downloadStore.updateSelectedDownloadTasks(plexServer.id, $event)">
					<template #cell-title="{ data }: { data: IDownloadTableNode }">
						<QMediaTypeIcon
							v-if="data.mediaType"
							:media-type="data.mediaType"
							class="q-mr-sm"
							:size="26" />
						<DownloadSourceTitle
							:task="data" />
					</template>
					<template #cell-status="{ data }: { data: IDownloadTableNode }">
						<QText
							:cy="`column-status-${data.id}`"
							:value="translateDownloadStatus(data.status)" />
					</template>
					<template #cell-actions="{ data }: { data: IDownloadTableNode }">
						<QRow
							justify="start"
							no-wrap>
							<QCol cols="auto">
								<IconSquareButton
									v-for="action in data.actions"
									:key="`${data.id}-${kebabCase(action.type)}`"
									:cy="`column-actions-${kebabCase(action.type)}-${data.id}`"
									:disabled="action.disabled"
									:icon="toButtonIcon(action.type)"
									:aria-label="`${String(action.type)}: ${data.title}`"
									:loading="action.loading"
									dense
									@click.stop="onTableAction({ action: action.type, data })" />
							</QCol>
						</QRow>
					</template>
				</QTreeTable>
			</div>
			<QVirtualScroll
				v-if="$q.screen.lt.md"
				class="download-cards"
				data-cy="download-mobile-list"
				:items="mobileNodes"
				:virtual-scroll-item-size="155">
				<template #default="{ item: entry }: { item: MobileDownloadNode }">
					<article
						:key="String(entry.node.key)"
						class="download-card"
						:class="{ 'download-card--child': entry.depth > 0 }"
						:style="{ '--download-depth': entry.depth }">
						<div class="download-card__top">
							<QMediaTypeIcon
								v-if="entry.node.data.mediaType"
								:media-type="entry.node.data.mediaType"
								aria-hidden="true"
								:size="18" />
							<div class="download-card__identity">
								<DownloadSourceTitle
									:task="entry.node.data"
									class="download-card__title" />
								<QText
									:cy="`column-status-${entry.node.data.id}`"
									class="download-card__status"
									:value="translateDownloadStatus(entry.node.data.status)" />
							</div>
						</div>
						<QProgressBar
							size="16px"
							rounded
							:cy="`column-percentage-${entry.node.data.id}`"
							:value="entry.node.data.percentage" />
						<dl class="download-card__metrics">
							<div class="download-card__metric">
								<dt>{{ t('components.downloads-table.columns.data-received') }}</dt>
								<dd>
									<QFileSize
										:cy="`column-dataReceived-${entry.node.data.id}`"
										:size="entry.node.data.dataReceived" />
								</dd>
							</div>
							<div class="download-card__metric">
								<dt>{{ t('components.downloads-table.columns.data-total') }}</dt>
								<dd>
									<QFileSize
										:cy="`column-dataTotal-${entry.node.data.id}`"
										:size="entry.node.data.dataTotal" />
								</dd>
							</div>
							<div
								v-if="entry.node.data.status !== DownloadStatus.Completed"
								class="download-card__metric">
								<dt>{{ t('components.downloads-table.columns.speed') }}</dt>
								<dd>
									<QFileSize
										:cy="`column-downloadSpeed-${entry.node.data.id}`"
										:size="entry.node.data.downloadSpeed"
										speed />
								</dd>
							</div>
							<div
								v-if="entry.node.data.status !== DownloadStatus.Completed"
								class="download-card__metric">
								<dt>{{ t('components.downloads-table.columns.time-remaining') }}</dt>
								<dd>
									<QDuration
										:cy="`column-timeRemaining-${entry.node.data.id}`"
										:value="entry.node.data.timeRemaining"
										short />
								</dd>
							</div>
						</dl>
						<div class="download-card__actions">
							<q-btn
								v-if="entry.hasChildren"
								flat
								round
								dense
								:icon="isMobileNodeExpanded(entry.node) ? 'mdi-chevron-down' : 'mdi-chevron-right'"
								:aria-label="entry.node.data.title"
								:aria-expanded="isMobileNodeExpanded(entry.node)"
								:data-cy="`download-node-toggle-${entry.node.data.id}`"
								@click.stop="toggleMobileNode(entry.node)" />
							<q-checkbox
								:data-cy="`tree-select-${entry.node.key}`"
								:model-value="getMobileSelectionValue(entry.node)"
								:aria-label="`${t('general.commands.selection')} ${entry.node.data.title}`"
								@update:model-value="toggleMobileSelection(entry.node, $event === true)" />
							<IconSquareButton
								v-for="action in entry.node.data.actions"
								:key="`${entry.node.data.id}-${kebabCase(action.type)}`"
								:cy="`column-actions-${kebabCase(action.type)}-${entry.node.data.id}`"
								:disabled="action.disabled"
								:icon="toButtonIcon(action.type)"
								:aria-label="`${String(action.type)}: ${entry.node.data.title}`"
								:loading="action.loading"
								@click.stop="onTableAction({ action: action.type, data: entry.node.data })" />
						</div>
					</article>
				</template>
			</QVirtualScroll>
		</template>
	</q-expansion-item>

	<!-- Clear Completed Confirmation Dialog  -->
	<ConfirmationDialog
		:id="plexServer.id"
		:confirm-loading="clearCompletedLoading"
		:name="DialogType.ClearCompletedDownloadsConfirmationDialog"
		:title="t('components.downloads-table.clear-completed.confirmation.title')"
		:text="t('components.downloads-table.clear-completed.confirmation.text')"
		@confirm="clearCompletedByServer" />
</template>

<script setup lang="ts">
import { get, set } from '@vueuse/core';
import { useSubscription } from '@vueuse/rxjs';
import { finalize } from 'rxjs';
import type { TreeNode } from 'primevue/treenode';
import type { DownloadProgressDTO, PlexServerDTO } from '@dto';
import { DownloadActions, DownloadStatus } from '@dto';
import { ButtonType, DialogType } from '@enums';
import type { IDownloadTableNode, ISelection } from '@interfaces';
import type { QTreeTableColumn } from '@props';
import { QTreeTableColumnType } from '@props';
import { kebabCase } from 'lodash-es';
import { useDownloadStore, useServerConnectionStore, useDialogStore, useServerStore, useAccountStore } from '@store';
import { showErrorNotification, toDownloadActions, translateDownloadStatus } from '@composables';
import Convert from '@class/Convert';
import { useI18n } from '#imports';

interface DownloadTreeNode extends TreeNode {
	data: IDownloadTableNode;
	children?: DownloadTreeNode[];
}
interface MobileDownloadNode {
	node: DownloadTreeNode;
	depth: number;
	hasChildren: boolean;
}
interface MappedDownloadNodeCache {
	treeNode: DownloadTreeNode;
	children: DownloadTreeNode[];
	childrenData: IDownloadTableNode[];
	status: DownloadStatus;
	percentage: number;
	dataReceived: number;
	dataTotal: number;
	downloadSpeed: number;
	timeRemaining: number;
	title: string;
	mediaType: DownloadProgressDTO['mediaType'];
	loadingAction: DownloadActions | undefined;
}

const props = defineProps<{
	loading?: boolean;
	plexServer: PlexServerDTO;
	downloadRows: DownloadProgressDTO[];
}>();

const treeNodeCache = new WeakMap<DownloadProgressDTO, MappedDownloadNodeCache>();
const treeNodeListCache = new WeakMap<DownloadProgressDTO[], DownloadTreeNode[]>();
const { t } = useI18n();
const getDownloadTableColumns: QTreeTableColumn[] = [
	{
		header: t('components.downloads-table.columns.title'),
		field: 'title',
		headerStyle: 'width: 240px;',
	},
	{
		header: t('components.downloads-table.columns.status'),
		field: 'status',
		align: 'right',
		width: 150,
	},
	{
		header: t('components.downloads-table.columns.data-received'),
		field: 'dataReceived',
		type: QTreeTableColumnType.FileSize,
		align: 'right',
		width: 120,
	},
	{
		header: t('components.downloads-table.columns.data-total'),
		field: 'dataTotal',
		type: QTreeTableColumnType.FileSize,
		width: 120,
		align: 'right',
	},
	{
		header: t('components.downloads-table.columns.speed'),
		field: 'downloadSpeed',
		type: QTreeTableColumnType.FileSpeed,
		align: 'right',
		width: 120,
	},
	{
		header: t('components.downloads-table.columns.time-remaining'),
		field: 'timeRemaining',
		type: QTreeTableColumnType.Duration,
		align: 'left',
		width: 120,
	},
	{
		header: t('components.downloads-table.columns.percentage'),
		field: 'percentage',
		type: QTreeTableColumnType.Percentage,
		align: 'right',
		width: 120,
	},
	{
		header: t('components.downloads-table.columns.actions'),
		field: 'actions',
		type: QTreeTableColumnType.Actions,
		width: 150,
		align: 'right',
		sortable: false,
	},
];

const loadingActionById = shallowRef<ReadonlyMap<string, DownloadActions>>(new Map());
const isExpanded = ref(true);
const clearCompletedLoading = ref(false);
const collapsedMobileNodeKeys = shallowRef<ReadonlySet<string>>(new Set());

const telemetry = useTelemetry();
const serverStore = useServerStore();
const downloadStore = useDownloadStore();
const dialogStore = useDialogStore();
const serverConnectionStore = useServerConnectionStore();
const accountStore = useAccountStore();
const $q = useQuasar();

const nodes = computed((): DownloadTreeNode[] => {
	return mapToTreeNodes(props.downloadRows);
});
const mobileNodes = computed(() => flattenNodes(get(nodes)));
const selectedIds = computed(() => downloadStore.getSelectedDownloadTaskIds(props.plexServer.id));
const canResume = computed(() => props.plexServer.isEnabled && props.plexServer.isDownloadsPausedByUser && props.downloadRows.length > 0);
const hasCompletedDownloads = computed((): boolean => {
	return containsCompletedTasks(props.downloadRows);
});

function flattenNodes(value: DownloadTreeNode[], depth = 0): MobileDownloadNode[] {
	return value.flatMap((node) => {
		const hasChildren = (node.children?.length ?? 0) > 0;
		const entry = { node, depth, hasChildren };

		if (!hasChildren || !isMobileNodeExpanded(node)) {
			return [entry];
		}

		return [entry, ...flattenNodes(node.children ?? [], depth + 1)];
	});
}
function isMobileNodeExpanded(node: DownloadTreeNode): boolean {
	return !get(collapsedMobileNodeKeys).has(String(node.key));
}
function toggleMobileNode(node: DownloadTreeNode): void {
	const key = String(node.key);
	const collapsedKeys = new Set(get(collapsedMobileNodeKeys));

	if (collapsedKeys.has(key)) {
		collapsedKeys.delete(key);
	} else {
		collapsedKeys.add(key);
	}

	set(collapsedMobileNodeKeys, collapsedKeys);
}
function mapToTreeNodes(value: DownloadProgressDTO[], loadingActions = get(loadingActionById)): DownloadTreeNode[] {
	const previous = treeNodeListCache.get(value);
	let next = previous;
	let changed = previous === undefined || previous.length !== value.length;

	if (changed) {
		next = previous?.slice(0, value.length) ?? new Array<DownloadTreeNode>(value.length);
	}

	for (let index = 0; index < value.length; index++) {
		const mappedNode = mapToTreeNode(value[index]!, loadingActions);
		if (next![index] === mappedNode) continue;

		if (!changed) {
			next = previous!.slice();
			changed = true;
		}

		next![index] = mappedNode;
	}

	if (!changed) return previous!;

	treeNodeListCache.set(value, next!);
	return next!;
}
function mapToTreeNode(node: DownloadProgressDTO, loadingActions: ReadonlyMap<string, DownloadActions>): DownloadTreeNode {
	const children = mapToTreeNodes(node.children, loadingActions);
	const loadingAction = loadingActions.get(node.id);
	const cached = treeNodeCache.get(node);

	if (cached
		&& cached.children === children
		&& cached.status === node.status
		&& cached.percentage === node.percentage
		&& cached.dataReceived === node.dataReceived
		&& cached.dataTotal === node.dataTotal
		&& cached.downloadSpeed === node.downloadSpeed
		&& cached.timeRemaining === node.timeRemaining
		&& cached.title === node.title
		&& cached.mediaType === node.mediaType
		&& cached.treeNode.data.mediaId === node.mediaId
		&& cached.treeNode.data.plexLibraryId === node.plexLibraryId
		&& cached.loadingAction === loadingAction) {
		return cached.treeNode;
	}

	const childrenData = cached?.children === children
		? cached.childrenData
		: children.map((child) => child.data);
	const data = {
		...node,
		key: node.id,
		label: node.title,
		children: childrenData,
		actions: toDownloadActions(node.status).map((action) => ({
			type: action,
			loading: loadingAction === action,
			disabled: loadingAction !== undefined && action !== loadingAction,
		})),
	};
	const treeNode = {
		key: node.id,
		label: node.title,
		data,
		children,
	};

	treeNodeCache.set(node, {
		treeNode,
		children,
		childrenData,
		status: node.status,
		percentage: node.percentage,
		dataReceived: node.dataReceived,
		dataTotal: node.dataTotal,
		downloadSpeed: node.downloadSpeed,
		timeRemaining: node.timeRemaining,
		title: node.title,
		mediaType: node.mediaType,
		loadingAction,
	});

	return treeNode;
}
function getMobileSelectionValue(node: DownloadTreeNode): boolean | null {
	const selection = downloadStore.getSelectedDownloadTasks(props.plexServer.id)[String(node.key)];
	return selection?.checked ? true : selection?.partialChecked ? null : false;
}
function toggleMobileSelection(node: DownloadTreeNode, selected: boolean): void {
	const current = downloadStore.getSelectedDownloadTasks(props.plexServer.id);
	const checkedKeys = new Set<string>();
	for (const key in current) {
		if (current[key]?.checked) {
			checkedKeys.add(key);
		}
	}

	applyMobileSubtreeSelection(node, checkedKeys, selected);

	downloadStore.updateSelectedDownloadTasks(props.plexServer.id, normalizeSelectionKeys(get(nodes), checkedKeys));
}
function applyMobileSubtreeSelection(node: DownloadTreeNode, checkedKeys: Set<string>, selected: boolean): void {
	const key = String(node.key);
	if (selected) checkedKeys.add(key);
	else checkedKeys.delete(key);
	if (!node.children?.length) return;
	for (const child of node.children) {
		applyMobileSubtreeSelection(child, checkedKeys, selected);
	}
}
function normalizeSelectionKeys(tree: DownloadTreeNode[], checkedKeys: Set<string>): Record<string, {
	checked: boolean;
	partialChecked: boolean;
}> {
	const selection: Record<string, { checked: boolean; partialChecked: boolean }> = {};
	const visit = (node: DownloadTreeNode): { checked: boolean; partialChecked: boolean } => {
		const children = node.children;
		if (!children?.length) {
			const checked = checkedKeys.has(String(node.key));
			const state = { checked, partialChecked: false };
			if (checked) selection[String(node.key)] = state;
			return state;
		}

		let allChecked = true;
		let hasSelectedChild = false;
		for (const child of children) {
			const childState = visit(child);
			if (!childState.checked) allChecked = false;
			if (childState.checked || childState.partialChecked) hasSelectedChild = true;
		}

		const state = {
			checked: allChecked,
			partialChecked: !allChecked && hasSelectedChild,
		};
		if (state.checked || state.partialChecked) selection[String(node.key)] = state;
		return state;
	};
	for (const node of tree) {
		visit(node);
	}
	return selection;
}
function onTableAction({ action, data }: { action: DownloadActions; data: IDownloadTableNode }) {
	const ids: string[] = [data.id];

	if (action === DownloadActions.Details) {
		telemetry.downloadDetailsOpened(data, props.plexServer.id);
		dialogStore.openDownloadTaskDetailsDialog(data.id);
		return;
	}

	const newIds: string[] = [];
	collectNodeIds(data, newIds);
	const nextLoading = new Map(get(loadingActionById));
	for (const id of newIds) {
		nextLoading.set(id, action);
	}
	set(loadingActionById, nextLoading);

	const clearLoading = () => {
		const currentLoading = get(loadingActionById);
		const updatedLoading = new Map(currentLoading);
		let changed = false;
		for (const id of newIds) {
			if (updatedLoading.delete(id)) {
				changed = true;
			}
		}
		if (changed) {
			set(loadingActionById, updatedLoading);
		}
	};

	const reportFailure = () => {
		if (action === DownloadActions.Start && get(canResume)) {
			showErrorNotification(t('components.downloads-table.start-paused', { serverName: serverStore.getServerName(props.plexServer.id) }), 5000);
			return;
		}
		showErrorNotification(t('components.downloads-table.action-unconfirmed', { title: data.title }), 5000);
	};
	useSubscription(downloadStore.executeDownloadCommand(action, ids, props.plexServer.id).pipe(finalize(clearLoading)).subscribe({
		next: (result) => {
			if (!result.isSuccess) reportFailure();
		},
		error: reportFailure,
	}));
}
function toButtonIcon(action: DownloadActions): string {
	switch (action) {
		case DownloadActions.Details:
			return Convert.buttonTypeToIcon(ButtonType.Details);

		case DownloadActions.Delete:
			return Convert.buttonTypeToIcon(ButtonType.Delete);

		case DownloadActions.Start:
			return Convert.buttonTypeToIcon(ButtonType.Start);

		case DownloadActions.Pause:
			return Convert.buttonTypeToIcon(ButtonType.Pause);

		case DownloadActions.Stop:
			return Convert.buttonTypeToIcon(ButtonType.Stop);

		case DownloadActions.Clear:
			return Convert.buttonTypeToIcon(ButtonType.Clear);

		case DownloadActions.Restart:
			return Convert.buttonTypeToIcon(ButtonType.Restart);

		default:
			return Convert.buttonTypeToIcon(ButtonType.None);
	}
}
function toggleExpanded() {
	set(isExpanded, !get(isExpanded));
}
function getToggleServerLabel(serverName: string): string {
	const action = get(isExpanded) ? t('components.downloads-table.collapse') : t('components.downloads-table.expand');
	return t('components.downloads-table.toggle-server', { action, serverName });
}
function openClearCompletedDialog() {
	if (!get(hasCompletedDownloads)) {
		return;
	}

	dialogStore.openDialog(DialogType.ClearCompletedDownloadsConfirmationDialog, props.plexServer.id);
}
function closeClearCompletedDialog() {
	dialogStore.closeDialog(DialogType.ClearCompletedDownloadsConfirmationDialog, props.plexServer.id);
}
function clearCompletedByServer() {
	if (get(clearCompletedLoading)) {
		return;
	}

	set(clearCompletedLoading, true);
	const reportFailure = () => showErrorNotification(t('components.downloads-table.clear-unconfirmed', { serverName: serverStore.getServerName(props.plexServer.id) }), 5000);
	useSubscription(
		downloadStore.executeDownloadCommand(DownloadActions.Clear, [], props.plexServer.id)
			.pipe(finalize(() => set(clearCompletedLoading, false)))
			.subscribe({
				next: (result) => {
					if (result.isSuccess) closeClearCompletedDialog();
					else reportFailure();
				},
				error: reportFailure,
			}),
	);
}
function containsCompletedTasks(downloadRows: DownloadProgressDTO[]): boolean {
	for (const downloadRow of downloadRows) {
		if (downloadRow.status === DownloadStatus.Completed || containsCompletedTasks(downloadRow.children ?? [])) {
			return true;
		}
	}

	return false;
}
function collectNodeIds(node: IDownloadTableNode, target: string[]): void {
	target.push(node.id);
	if (!node.children?.length) return;
	for (const child of node.children) {
		collectNodeIds(child, target);
	}
}

defineEmits<{
	(e: 'selected', payload: ISelection): void;
	(e: 'delete-selected', serverId: number, ids: string[]): void;
}>();
</script>

<style lang="scss">
.downloads-table {
  // Let the wide tree table scroll without pushing the server controls off screen.
  contain: inline-size layout style;
}

.download-server-header {
  min-width: 0;
  min-height: 44px;
  gap: 0.5rem 1rem;
}

.download-server-header__selection {
  align-self: flex-start;
}

.download-server-header__title {
  display: flex;
  min-width: 0;
  flex: 1 1 24rem;
  flex-wrap: wrap;
  align-items: center;
  gap: 0.25rem 1rem;

  > .row {
    min-width: 0;
    max-width: 100%;
  }
}

.download-server-header__actions {
  min-width: 0;
  max-width: 100%;
}

.download-server-header__buttons {
  gap: 0.5rem;

  > .col-auto {
    max-width: 100%;
  }
}

.download-server-header--waiting .download-server-header__actions {
  flex-basis: 100%;
}

@media (min-width: $breakpoint-md-min) {
  .download-server-header.row {
    display: grid;
    grid-template-columns: minmax(0, 1fr) fit-content(28%) minmax(0, 1fr);
    gap: 0.125rem 0.75rem;
  }

  .download-server-header__title {
    display: contents;
  }

  .download-server-header__name {
    grid-area: 1 / 2;
    justify-self: center;
  }

  .download-server-header__selection,
  .download-server-header .server-queue-summary {
    grid-column: 1;
    min-width: 0;
  }

  .download-server-header__actions {
    grid-area: 1 / 3;
  }

  .download-server-header--selected {
    .download-server-header__name,
    .download-server-header__actions {
      grid-row: 1 / 3;
    }
  }

  .download-server-header--waiting .download-server-header__actions {
    grid-column: 1 / -1;
    grid-row: auto;
    order: 1;
  }
}

.inaccessible-item-text {
  text-decoration: line-through;
  opacity: 0.62;
}

@media (max-width: $breakpoint-sm-max) {
  .download-server-header__title,
  .download-server-header__selection {
    flex-basis: 100%;
  }

  .download-server-header__title {
    flex-direction: column;
    align-items: flex-start;
  }

  .download-server-header .q-btn {
    min-width: 44px;
    min-height: 44px;
  }
}

@media (max-width: $breakpoint-sm-max) {
  .downloads-table {
    margin: 0.5rem !important;
  }

  .download-cards {
    container: download-list / inline-size;
    min-width: 0;
    max-height: calc(100dvh - 180px);
    overflow-y: auto;
    padding: 0.375rem;
  }

  .download-cards .q-virtual-scroll__content {
    display: grid;
    gap: 0.375rem;
  }

  .download-card {
    display: grid;
    min-width: 0;
    gap: 0.375rem;
    padding: 0.5rem;
    border: 1px solid rgba(255, 255, 255, 0.2);
    border-radius: 8px;
    background: rgba(0, 0, 0, 0.2);
  }

  .download-card--child {
    padding-inline-start: calc(0.5rem + min(var(--download-depth) * 0.25rem, 0.75rem));
    border-inline-start: 3px solid rgba(255, 255, 255, 0.32);
    border-start-start-radius: 3px;
    border-end-start-radius: 3px;
    background: rgba(255, 255, 255, 0.04);
  }

  .download-card__top {
    display: grid;
    min-width: 0;
    grid-template-columns: auto minmax(0, 1fr);
    align-items: start;
    gap: 0.375rem;
  }

  .download-card__top > .q-media-type-icon {
    margin-block-start: 0.15rem;
  }

  .download-card__identity {
    grid-column: 2;
    min-width: 0;
  }

  .download-card__title {
    display: block;
    font-weight: 600;
    line-height: 1.25;
    overflow-wrap: anywhere;
    white-space: normal;
  }

  .download-card__status {
    margin-top: 0.125rem;
    font-size: 0.75rem;
    opacity: 0.85;
  }

  .download-card__metrics {
    display: grid;
    min-width: 0;
    margin: 0;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 0.25rem 0.5rem;
    font-variant-numeric: tabular-nums;
  }

  .download-card__metric {
    min-width: 0;

    dt {
      font-size: 0.75rem;
      opacity: 0.85;
    }

    dd {
      min-width: 0;
      margin: 0;
      overflow-wrap: anywhere;
    }
  }

  .download-card__actions {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    justify-content: flex-end;
    gap: 0.125rem;
    border-block-start: 1px solid rgba(255, 255, 255, 0.12);

    .q-checkbox {
      margin-inline-end: auto;
    }

    .q-btn,
    .q-checkbox {
      min-inline-size: 44px;
      min-block-size: 44px;
    }
  }
}

@container download-list (inline-size >= 22rem) {
  .download-card__metrics {
    grid-template-columns: repeat(auto-fit, minmax(5rem, 1fr));
  }
}
</style>
