<template>
	<QSection :header="onlyDefaults ? '' : $t('components.folder-paths-overview.main.header')">
		<q-tabs
			v-if="!onlyDefaults"
			v-model="activeFolderType"
			active-color="primary"
			align="justify"
			indicator-color="primary"
			mobile-arrows
			outside-arrows
			class="folder-path-tabs">
			<q-tab
				v-for="tab in folderPathTabs"
				:key="tab.folderType"
				:name="tab.folderType"
				:no-caps="true"
				:aria-label="tab.header"
				:data-cy="`folder-path-tab-${kebabCase(tab.folderType)}`">
				<q-icon
					v-if="tab.folderType === FolderType.DownloadFolder"
					name="mdi-download"
					class="q-mr-sm" />
				<QMediaTypeIcon
					v-else
					:media-type="tab.mediaType"
					class="q-mr-sm" />
				<span class="folder-path-tab-label">{{ tab.header }}</span>
			</q-tab>
		</q-tabs>

		<div
			v-if="!onlyDefaults && additionalUnhealthyFolderPaths.length"
			class="q-mt-md"
			data-cy="additional-unhealthy-folder-paths">
			<HelpRow
				v-for="folderPath in additionalUnhealthyFolderPaths"
				:key="folderPath.id"
				class="folder-path-row"
				:col-label="3"
				:col-content="8"
				:edit-model="folderPath.displayName"
				:title="folderPath.displayName"
				:label="folderPath.displayName"
				:text="folderHealthReason(folderPath, t)">
				<QRow no-wrap align="center" :cy="`additional-path-${folderPath.id}-row`">
					<QCol cols="grow" class="folder-path-directory">
						<q-input :model-value="folderPath.directory" readonly class="folder-path-input">
							<IconSquareButton
								v-if="folderPath.folderType === FolderType.GamesVideosFolder"
								class="folder-path-browse-button"
								:cy="`additional-path-${folderPath.id}-edit-button`"
								icon="mdi-folder-open-outline"
								:disabled="folderPathStore.isFolderPathSaving(folderPath.id)"
								:aria-label="$t('components.folder-paths-overview.edit-path', { displayName: folderPath.displayName })"
								@click="dialogStore.openDirectoryBrowserDialog(folderPath)" />
						</q-input>
						<div class="q-mt-xs">{{ folderHealthReason(folderPath, t) }}</div>
					</QCol>
				</QRow>
			</HelpRow>
		</div>

		<div :class="{ 'q-mt-md': !onlyDefaults }">
			<HelpRow
				v-for="folderPath in visibleFolderPaths"
				:key="folderPath.id"
				class="folder-path-row"
				:col-label="3"
				:col-content="8"
				:edit-model="folderPath.displayName"
				:allow-label-edit="!onlyDefaults && activeFolderPathGroup?.isFolderNameEditable && !folderPath.isDefault"
				:label-edit-disabled="folderPathStore.isFolderPathSaving(folderPath.id)"
				:title="toTranslation(folderPath.folderType).title"
				:label="toTranslation(folderPath.folderType).label"
				:text="toTranslation(folderPath.folderType).text"
				@update:edit-model="saveDisplayName(folderPath.id, $event!)">
				<QRow
					no-wrap
					align="center"
					:cy="`${getFolderPathCyPrefix(folderPath)}-row`">
					<QCol
						cols="grow"
						class="folder-path-directory">
						<q-input
							:model-value="folderPath.directory"
							bottom-slots
							class="folder-path-input"
							:data-cy="`${getFolderPathCyPrefix(folderPath)}-input`"
							readonly>
							<IconSquareButton
								class="folder-path-browse-button"
								:cy="`${getFolderPathCyPrefix(folderPath)}-edit-button`"
								icon="mdi-folder-open-outline"
								:disabled="folderPathStore.isFolderPathSaving(folderPath.id)"
								:aria-label="$t('components.folder-paths-overview.edit-path', { displayName: folderPath.displayName })"
								@click="dialogStore.openDirectoryBrowserDialog(folderPath)" />
							<template #hint>
								<span
									v-if="folderPath.availableFreeSpace != null && folderPath.totalSize != null && folderPath.totalSize > 0"
									:data-cy="`${getFolderPathCyPrefix(folderPath)}-capacity`">
									{{ $t('components.folder-paths-overview.capacity', {
										available: formatBytes(folderPath.availableFreeSpace),
										total: formatBytes(folderPath.totalSize),
										percentage: ((folderPath.availableFreeSpace / folderPath.totalSize) * 100).toFixed(2),
									}) }}
								</span>
							</template>
						</q-input>
						<div
							v-if="folderPathStore.isFolderPathUnhealthy(folderPath)"
							:data-cy="`folder-path-reason-${folderPath.id}`"
							class="q-mt-xs">
							{{ folderHealthReason(folderPath, t) }}
						</div>
					</QCol>
					<QCol
						:width="56"
						class="folder-path-action">
						<ValidIcon
							:cy="`${getFolderPathCyPrefix(folderPath)}-valid-icon`"
							:valid="folderPath.health === FolderPathHealth.Unavailable ? ValidationLevel.Warning
								: folderPathStore.isFolderPathUnhealthy(folderPath) ? ValidationLevel.Invalid : ValidationLevel.Valid"
							:text="folderHealthReason(folderPath, t)" />
					</QCol>
					<QCol
						v-if="!onlyDefaults && activeFolderPathGroup?.isFolderDeletable && !folderPath.isDefault"
						:width="56"
						class="folder-path-action">
						<DeleteIconButton
							:cy="`${getFolderPathCyPrefix(folderPath)}-delete-button`"
							@click="deleteFolderPath(folderPath)" />
					</QCol>
				</QRow>
			</HelpRow>
		</div>

		<QRow v-if="!onlyDefaults" class="q-mt-md" justify="center">
			<QCol cols="auto">
				<q-btn
					outline
					icon="mdi-refresh"
					:label="$t('components.folder-health.recheck')"
					data-cy="folder-paths-recheck"
					:loading="isHealthRecheckBusy"
					:aria-busy="isHealthRecheckBusy"
					@click="recheckFolderHealth" />
			</QCol>
		</QRow>
		<QRow
			v-if="!onlyDefaults && activeFolderPathGroup?.isFolderAddable"
			class="q-my-sm"
			justify="center">
			<QCol cols="auto">
				<AddIconButton
					:aria-label="$t('components.folder-paths-overview.add-path', { header: activeFolderPathGroup.header })"
					:cy="`${kebabCase(activeFolderPathGroup.folderType)}-add-button`"
					@click="addFolderPath(activeFolderPathGroup)" />
			</QCol>
		</QRow>
	</QSection>

	<ConfirmationDialog
		:name="DialogType.FolderPathDeleteConfirmationDialog"
		:title="$t('confirmation.delete-folder-path.title')"
		:text="$t('confirmation.delete-folder-path.text', { displayName: pendingDeleteFolderPath?.displayName ?? '' })"
		:warning="deleteFolderPathError"
		:confirm-label="$t('general.commands.delete')"
		:confirm-loading="deleteFolderPathSaving"
		:disable-cancel="deleteFolderPathSaving"
		@cancel="cancelDeleteFolderPath"
		@confirm="confirmDeleteFolderPath" />

	<!--	Directory Browser	-->
	<DirectoryBrowser
		:saving="directoryBrowserSaving"
		:error-message="directoryBrowserError"
		@opened="onDirectoryBrowserOpened"
		@closed="onDirectoryBrowserClosed"
		@confirm="confirmDirectoryBrowser" />
</template>

<script lang="ts" setup>
import prettyBytes from 'pretty-bytes';
import { get, set } from '@vueuse/core';
import { finalize } from 'rxjs';
import { type FolderPathDTO, FolderPathHealth, FolderType } from '@dto';
import type { IFolderPathGroup, IHelp, ResultDTO } from '@interfaces';
import { DialogType, ValidationLevel } from '@enums';
import { kebabCase } from 'lodash-es';
import { showErrorNotification, useI18n } from '#imports';
import { useDialogStore, useFolderPathStore, useLocalizationStore } from '@store';
import { useSubscription } from '@vueuse/rxjs';
import { folderHealthReason } from '@composables/folderHealthReason';

let directoryWriteSession = 0;
let deleteWriteSession = 0;
let displayNameWriteSession = 0;
const props = withDefaults(defineProps<{ onlyDefaults?: boolean }>(), {
	onlyDefaults: false,
});

const activeFolderType = ref(FolderType.DownloadFolder);
const pendingDeleteFolderPath = ref<FolderPathDTO | null>(null);
const directoryBrowserSaving = ref(false);
const directoryBrowserError = ref('');
const isHealthRecheckBusy = ref(false);
const deleteFolderPathSaving = ref(false);
const deleteFolderPathError = ref('');

const { t } = useI18n();
const dialogStore = useDialogStore();
const folderPathStore = useFolderPathStore();
const localizationStore = useLocalizationStore();

function formatBytes(bytes: number): string {
	return bytes === 0
		? '0 B'
		: prettyBytes(bytes, { locale: localizationStore.getLanguageLocale.bcp47Code || 'en-US' });
}

const folderPathTabs = computed<IFolderPathGroup[]>(() => folderPathStore.getFolderPathsGroups(false, t));
const activeFolderPathGroup = computed<IFolderPathGroup | undefined>(() =>
	get(folderPathTabs).find((group) => group.folderType === get(activeFolderType)),
);
const visibleFolderPaths = computed(() => props.onlyDefaults ? folderPathStore.getDefaultFolderPaths : get(activeFolderPathGroup)?.paths ?? []);
const additionalUnhealthyFolderPaths = computed(() => folderPathStore.unhealthyFolderPaths.filter((folderPath) =>
	!get(folderPathTabs).some((tab) => tab.folderType === folderPath.folderType),
));

function recheckFolderHealth(): void {
	if (get(isHealthRecheckBusy)) return;
	set(isHealthRecheckBusy, true);
	useSubscription(
		folderPathStore.refreshFolderPaths(true).pipe(finalize(() => set(isHealthRecheckBusy, false))).subscribe({
			next: (result) => {
				if (!result.isSuccess || !result.value) showErrorNotification(formatErrorResponse(result));
			},
			error: (error: unknown) => showErrorNotification(formatErrorResponse(error)),
		}),
	);
}

function onDirectoryBrowserOpened(): void {
	directoryWriteSession += 1;
	set(directoryBrowserSaving, false);
	set(directoryBrowserError, '');
}
function onDirectoryBrowserClosed(): void {
	directoryWriteSession += 1;
	set(directoryBrowserSaving, false);
	set(directoryBrowserError, '');
}
function completeDirectoryWrite(result: ResultDTO<FolderPathDTO>, session: number): void {
	if (session !== directoryWriteSession) {
		return;
	}

	if (result.isSuccess && result.value) {
		set(directoryBrowserError, '');
		dialogStore.closeDialog(DialogType.DirectoryBrowserDialog);
		return;
	}

	set(directoryBrowserError, formatErrorResponse(result));
}
function confirmDirectoryBrowser(path: FolderPathDTO): void {
	if (get(directoryBrowserSaving) || folderPathStore.isFolderPathSaving(path.id)) {
		return;
	}

	const session = directoryWriteSession;
	set(directoryBrowserSaving, true);
	set(directoryBrowserError, '');

	const request$ = path.id === 0
		? folderPathStore.createFolderPath(path)
		: folderPathStore.setFolderPathDirectory(path.id, path.directory);

	useSubscription(
		request$
			.pipe(finalize(() => {
				if (session === directoryWriteSession) {
					set(directoryBrowserSaving, false);
				}
			}))
			.subscribe({
				next: (result: ResultDTO<FolderPathDTO>) => completeDirectoryWrite(result, session),
				error: (error: unknown) => {
					if (session === directoryWriteSession) {
						set(directoryBrowserError, formatErrorResponse(error));
					}
				},
			}),
	);
}
function addFolderPath(folderGroup: IFolderPathGroup): void {
	let displayName = '';
	switch (folderGroup.folderType) {
		case FolderType.DownloadFolder:
			displayName = t('components.folder-paths-overview.download.default-name');
			break;
		case FolderType.MovieFolder:
			displayName = t('components.folder-paths-overview.movie.default-name');
			break;
		case FolderType.TvShowFolder:
			displayName = t('components.folder-paths-overview.tv-show.default-name');
			break;
		case FolderType.MusicFolder:
			displayName = t('components.folder-paths-overview.music.default-name');
			break;
		case FolderType.PhotosFolder:
			displayName = t('components.folder-paths-overview.photos.default-name');
			break;
		case FolderType.OtherVideosFolder:
			displayName = t('components.folder-paths-overview.other-videos.default-name');
			break;
		default:
			throw new Error(`Unknown folder type: ${folderGroup.folderType}`);
	}

	dialogStore.openDirectoryBrowserDialog({
		id: 0,
		displayName,
		directory: '',
		folderType: folderGroup.folderType,
		mediaType: folderGroup.mediaType,
		isValid: false,
		isDefault: false,
		availableFreeSpace: null,
		totalSize: null,
	});
}
function deleteFolderPath(folderPath: FolderPathDTO): void {
	if (folderPath.isDefault || get(deleteFolderPathSaving)) {
		return;
	}

	deleteWriteSession += 1;
	set(pendingDeleteFolderPath, folderPath);
	set(deleteFolderPathError, '');
	dialogStore.openDialog(DialogType.FolderPathDeleteConfirmationDialog);
}
function cancelDeleteFolderPath(): void {
	if (get(deleteFolderPathSaving)) {
		return;
	}

	deleteWriteSession += 1;
	set(pendingDeleteFolderPath, null);
	set(deleteFolderPathError, '');
}
function confirmDeleteFolderPath(): void {
	if (get(deleteFolderPathSaving)) {
		return;
	}

	const folderPath = get(pendingDeleteFolderPath);
	if (!folderPath) {
		return;
	}

	const session = deleteWriteSession;
	set(deleteFolderPathSaving, true);
	set(deleteFolderPathError, '');
	useSubscription(
		folderPathStore.deleteFolderPath(folderPath.id)
			.pipe(finalize(() => {
				if (session === deleteWriteSession) {
					set(deleteFolderPathSaving, false);
				}
			}))
			.subscribe({
				next: (result: ResultDTO) => {
					if (session !== deleteWriteSession) {
						return;
					}

					if (result.isSuccess) {
						dialogStore.closeDialog(DialogType.FolderPathDeleteConfirmationDialog);
						set(pendingDeleteFolderPath, null);
						set(deleteFolderPathError, '');
						return;
					}

					set(deleteFolderPathError, formatErrorResponse(result));
				},
				error: (error: unknown) => {
					if (session === deleteWriteSession) {
						set(deleteFolderPathError, formatErrorResponse(error));
					}
				},
			}),
	);
}
function getFolderPathCyPrefix(folderPath: FolderPathDTO): string {
	return `${folderPath.isDefault ? 'default' : 'custom'}-${kebabCase(folderPath.folderType)}`;
}
function toTranslation(type: FolderType): IHelp {
	switch (type) {
		case FolderType.DownloadFolder:
			return {
				label: t('help.settings.paths.download-folder.label'),
				text: t('help.settings.paths.download-folder.text'),
				title: t('help.settings.paths.download-folder.title'),
			};
		case FolderType.MovieFolder:
			return {
				label: t('help.settings.paths.movie-folder.label'),
				text: t('help.settings.paths.movie-folder.text'),
				title: t('help.settings.paths.movie-folder.title'),
			};
		case FolderType.TvShowFolder:
			return {
				label: t('help.settings.paths.tv-show-folder.label'),
				text: t('help.settings.paths.tv-show-folder.text'),
				title: t('help.settings.paths.tv-show-folder.title'),
			};
		case FolderType.MusicFolder:
			return {
				label: t('help.settings.paths.music-folder.label'),
				text: t('help.settings.paths.music-folder.text'),
				title: t('help.settings.paths.music-folder.title'),
			};
		case FolderType.PhotosFolder:
			return {
				label: t('help.settings.paths.photos-folder.label'),
				text: t('help.settings.paths.photos-folder.text'),
				title: t('help.settings.paths.photos-folder.title'),
			};
		case FolderType.OtherVideosFolder:
			return {
				label: t('help.settings.paths.other-videos-folder.label'),
				text: t('help.settings.paths.other-videos-folder.text'),
				title: t('help.settings.paths.other-videos-folder.title'),
			};
		default:
			throw new Error('FolderType not supported');
	}
}
function saveDisplayName(id: number, value: string): void {
	const session = ++displayNameWriteSession;
	useSubscription(
		folderPathStore.setFolderPathDisplayName(id, value).subscribe({
			next: (result: ResultDTO<FolderPathDTO>) => {
				if (session !== displayNameWriteSession) {
					return;
				}
				if (!result.isSuccess || !result.value) {
					showErrorNotification(formatErrorResponse(result));
				}
			},
			error: (error: unknown) => {
				if (session === displayNameWriteSession) {
					showErrorNotification(formatErrorResponse(error));
				}
			},
		}),
	);
}

onBeforeUnmount(() => {
	directoryWriteSession += 1;
	deleteWriteSession += 1;
	displayNameWriteSession += 1;
});
</script>

<style lang="scss">
.folder-path-tabs {
  min-height: 72px;

  .q-tab {
    min-height: 72px;
  }
}

.folder-path-directory {
  min-width: 0;
}

.folder-path-action {
  display: flex;
  align-items: center;
  justify-content: center;
  transform: translateY(-8px);
}

.folder-path-input {
  .q-field__control {
    // Ensures the folder button is outlined to the right border
    padding: 0 0 0 12px;
  }
}

.folder-path-browse-button {
  min-width: 44px;
  min-height: 44px;
}

@media (max-width: $breakpoint-sm-max) {
  .folder-path-tabs {
    min-height: 48px;

    .q-tab {
      min-width: 0;
      min-height: 48px;
      padding-inline: 0.75rem;
    }

    .folder-path-tab-label {
      display: none;
    }

    .q-icon {
      margin-right: 0;
    }
  }
}

@media (max-width: $breakpoint-xs-max) {

  .folder-path-row {
    margin: 0.75rem 0.5rem;
    padding: 0.5rem;
    border: 1px solid currentcolor;
    border-radius: 8px;

    .help-row-label,
    .help-row-default-slot {
      flex: 0 0 100%;
      max-width: 100%;
    }

    .help-row-label {
      padding-inline: 0;
    }

    .editable-text-item {
      padding-inline: 0;
    }

    .editable-text-display,
    .editable-text-display .text-right {
      text-align: left !important;
    }

    .help-row-default-slot {
      padding: 0.25rem 0 0;
    }

    .folder-path-action {
      flex: 0 0 44px !important;
      max-width: 44px !important;
    }
  }
}
</style>
