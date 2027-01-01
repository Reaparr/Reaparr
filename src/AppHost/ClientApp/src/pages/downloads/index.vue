<template>
	<QPage>
		<template v-if="downloadStore.getServersWithDownloads.length > 0">
			<QScroll
				class="max-height-page-height-minus-app-bar"
				data-cy="downloads-scroll">
				<!--	The Download Table	-->
				<QRow
					justify="center"
					class="q-mb-lg">
					<QCol cols="12">
						<q-list>
							<DownloadsTable
								v-for="{ plexServer, downloads } in downloadStore.getServersWithDownloads"
								:key="plexServer.id"
								:download-rows="downloads"
								:plex-server="plexServer"
								@edit-schedule="editSchedule"
								@delete-selected="openDeleteDialog" />
						</q-list>
					</QCol>
				</QRow>
			</QScroll>
			<DownloadDetailsDialog />
		</template>
		<QRow
			v-else
			justify="center"
			class="q-pa-lg">
			<div
				v-if="downloadStore.initialSnapshot === 'loading'"
				role="status"
				data-cy="downloads-loading">
				<QSpinnerDots
					color="primary"
					size="24px" />
				{{ t('pages.downloads.loading') }}
			</div>
			<QAlert
				v-else-if="downloadStore.initialSnapshot === 'failed'"
				cy="downloads-load-failed"
				type="error">
				{{ t('pages.downloads.load-failed') }}
				<BaseButton
					cy="downloads-retry"
					:label="t('pages.downloads.retry')"
					@click="retryDownloads" />
			</QAlert>
			<QAlert
				v-else
				cy="downloads-empty">
				{{ t('pages.downloads.no-downloads') }}
			</QAlert>
		</QRow>
		<ServerDownloadScheduleEditor
			v-if="scheduleServer"
			:key="scheduleServer.id"
			dialog-only
			:plex-server="scheduleServer"
			@saved="refreshSchedule"
			@closed="scheduleServerId = null" />
		<QCardDialog
			:name="DialogType.GlobalDownloadScheduleDialog"
			persistent
			full-height
			width="1400px"
			aria-labelledby="global-schedule-title"
			cy="global-download-schedule-dialog">
			<template #title>
				<div class="row items-center no-wrap full-width">
					<h2 id="global-schedule-title" class="col text-h6 text-left q-ma-none">
						{{ t('components.server-download-status.global') }}
					</h2>
					<QBtn
						flat
						round
						icon="mdi-close"
						:aria-label="t('general.commands.close')"
						:disable="globalEditor?.isSaving"
						@click="dialogStore.closeDialog(DialogType.GlobalDownloadScheduleDialog)" />
				</div>
			</template>
			<DownloadScheduleSection ref="globalEditor" entry-point="downloads" />
		</QCardDialog>
		<ConfirmationDialog
			:name="DialogType.DeleteSelectedDownloadsConfirmationDialog"
			:title="t('pages.downloads.delete-title', { count: pendingDelete?.ids.length ?? 0 })"
			:text="t('pages.downloads.delete-text')"
			:warning="deleteFailed ? t('pages.downloads.delete-failed') : ''"
			:confirm-label="t('general.commands.delete')"
			:confirm-loading="deleting"
			:disable-cancel="deleting"
			@confirm="deleteSelected" />
	</QPage>
</template>

<script setup lang="ts">
import { finalize } from 'rxjs';
import { get, set } from '@vueuse/core';
import { useSubscription } from '@vueuse/rxjs';
import { DialogType } from '@enums';
import { useDialogStore, useDownloadStore, useServerStore } from '@store';

const { t } = useI18n();
const dialogStore = useDialogStore();
const downloadStore = useDownloadStore();
const serverStore = useServerStore();
const globalEditor = useTemplateRef<{ isSaving: boolean }>('globalEditor');
const scheduleServerId = ref<number | null>(null);
const scheduleServer = computed(() => {
	const id = get(scheduleServerId);
	return id === null ? null : serverStore.getServer(id);
});
const pendingDelete = shallowRef<{ serverId: number; ids: string[] }>();
const deleting = ref(false);
const deleteFailed = ref(false);

function editSchedule(serverId: number | null): void {
	if (serverId === null) dialogStore.openDialog(DialogType.GlobalDownloadScheduleDialog);
	else set(scheduleServerId, serverId);
}

function refreshSchedule(): void {
	const server = get(scheduleServer);
	if (server) useSubscription(serverStore.refreshPlexServer(server.id).subscribe());
}

function retryDownloads(): void {
	useSubscription(downloadStore.fetchDownloadList().subscribe());
}

function openDeleteDialog(serverId: number, ids: string[]): void {
	set(pendingDelete, { serverId, ids });
	set(deleteFailed, false);
	dialogStore.openDialog(DialogType.DeleteSelectedDownloadsConfirmationDialog);
}

function deleteSelected(): void {
	const pending = get(pendingDelete);
	if (get(deleting) || !pending) return;
	set(deleting, true);
	set(deleteFailed, false);
	useSubscription(downloadStore.deleteSelectedDownloads(pending.serverId, pending.ids)
		.pipe(finalize(() => set(deleting, false)))
		.subscribe({
			next: (result) => {
				if (!result.isSuccess) {
					set(deleteFailed, true);
					return;
				}
				dialogStore.closeDialog(DialogType.DeleteSelectedDownloadsConfirmationDialog);
			},
			error: () => set(deleteFailed, true),
		}));
}
</script>
