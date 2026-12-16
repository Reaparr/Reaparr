<template>
	<QCardDialog
		:name="DialogType.UpdateAvailableDialog"
		:content-height="updateStore.releaseNotes.length ? '80' : '0'"
		close-button
		cy="updatedialog-cy">
		<template #title>
			<div class="update-dialog__title">
				<span role="status" data-cy="update-status">{{ statusTitle }}</span>
				<span class="update-dialog__title-versions">
					<span class="update-dialog__title-version">
						{{ t('components.update-available-dialog.current-version', { version: globalStore.version }) }}
					</span>
					<span v-if="updateStore.hasUpdateAvailable" class="update-dialog__title-version">
						{{ t('components.update-available-dialog.latest-version', { version: updateStore.newestVersion }) }}
					</span>
				</span>
			</div>
		</template>

		<template #top-row>
			<div v-if="updateStore.updateCheckError && !updateStore.isChecking" class="text-warning q-py-sm" data-cy="update-error">
				{{ updateStore.updateCheckError === 'rate-limited' ? t('components.update-available-dialog.rate-limited') : t('components.update-available-dialog.unavailable') }}
				{{ updateStore.hasUpdateAvailable ? t('components.update-available-dialog.last-known') : '' }}
			</div>
		</template>

		<template #default>
			<div v-if="updateStore.releaseNotes.length" class="update-dialog">
				<div class="update-dialog__sidebar">
					<QScroll class="update-dialog__sidebar-scroll">
						<div class="update-dialog__sidebar-body">
							<q-tabs
								v-model="releaseIndex"
								vertical
								active-color="primary"
								indicator-color="primary"
								class="update-dialog__tabs"
								dense
								@update:model-value="onReleaseSelected">
								<q-tab
									v-for="(release, index) in updateStore.releaseNotes"
									:key="index"
									:name="index"
									class="update-dialog__tab">
									<div class="update-dialog__tab-content">
										<span class="update-dialog__tab-version">{{ release.version }}</span>
										<QDateTime
											:text="release.releaseDate"
											short-date />
									</div>
								</q-tab>
							</q-tabs>
						</div>
					</QScroll>
				</div>
				<div class="update-dialog__content">
					<q-tab-panels
						v-model="releaseIndex"
						animated
						vertical
						class="update-dialog__panels">
						<q-tab-panel
							v-for="(release, index) in updateStore.releaseNotes"
							:key="index"
							:name="index"
							class="update-dialog__panel">
							<QScroll class="update-dialog__panel-scroll">
								<div class="update-dialog__panel-body">
									<div class="update-dialog__panel-header">
										<div class="column">
											<ExternalLink
												v-if="release.releaseUrl"
												:href="release.releaseUrl"
												cy="selected-release"
												class="update-dialog__panel-version text-white">
												{{ release.version }} <q-icon name="mdi-open-in-new" />
											</ExternalLink>
											<span v-else class="update-dialog__panel-version">{{ release.version }}</span>
											<QDateTime
												:text="release.releaseDate"
												long-date
												time />
										</div>
									</div>

									<div
										v-if="release.notes"
										class="i18n-formatting update-dialog__notes">
										<VueMarkdown :source="release.notes" />
									</div>
									<p v-else>
										{{ t('components.update-available-dialog.no-notes') }}
									</p>
								</div>
							</QScroll>
						</q-tab-panel>
					</q-tab-panels>
				</div>
			</div>
			<div v-else-if="updateStore.hasUpdateAvailable" class="update-dialog__empty">
				{{ t('components.update-available-dialog.no-notes') }}
			</div>
		</template>

		<template #actions>
			<QRow
				justify="between"
				gutter="sm">
				<QCol cols="auto">
					<BaseButton
						cy="check-for-updates"
						flat
						:outline="false"
						icon="mdi-refresh"
						:loading="updateStore.isChecking"
						:disabled="updateStore.isChecking || updateStore.isDownloading || updateStore.isApplyingUpdate"
						:label="updateStore.updateCheckError ? t('components.update-available-dialog.retry') : t('components.update-available-dialog.check')"
						@click="checkForUpdates" />
				</QCol>
				<QCol>
					<QLinearProgress
						v-if="updateStore.isDownloading"
						:value="updateStore.downloadProgress / 100"
						color="primary"
						class="update-dialog__progress" />
				</QCol>
				<QCol cols="auto">
					<ExternalLink
						cy="update-changelog"
						href="https://www.reaparr.rocks/changelog?utm_source=reaparr&utm_medium=app&utm_campaign=product_help&utm_content=update_dialog">
						<BaseButton
							flat
							:outline="false"
							size="md"
							icon="mdi-open-in-new"
							:label="t('components.update-available-dialog.changelog')" />
					</ExternalLink>
				</QCol>
				<QCol v-if="globalStore.isDesktopMode" cols="auto">
					<BaseButton
						unelevated
						icon="mdi-update"
						:label="desktopUpdateButtonLabel"
						:disabled="!updateStore.hasUpdateAvailable || updateStore.isChecking || updateStore.isDownloading || updateStore.isApplyingUpdate"
						@click="runDesktopUpdate()" />
				</QCol>
			</QRow>
		</template>
	</QCardDialog>
</template>

<script setup lang="ts">
import { useUpdateStore } from '@store';
import { DialogType } from '@enums';
import { useI18n } from 'vue-i18n';
import { get, set } from '@vueuse/core';
import VueMarkdown from 'vue-markdown-render';
import QScroll from '@components/Common/QScroll.vue';

const releaseIndex = ref(0);

const telemetry = useTelemetry();
const { t } = useI18n();
const globalStore = useGlobalStore();
const updateStore = useUpdateStore();
const statusTitle = computed(() => {
	if (updateStore.isChecking) return t('components.update-available-dialog.checking');
	if (updateStore.updateCheckError) return t('components.update-available-dialog.failed');
	return updateStore.hasUpdateAvailable ? t('components.update-available-dialog.title') : t('components.update-available-dialog.up-to-date');
});

watch(() => updateStore.newestVersion, () => set(releaseIndex, 0));
watch(() => updateStore.releaseNotes.length, (length) => {
	if (get(releaseIndex) >= length) {
		set(releaseIndex, Math.max(0, length - 1));
	}
});

function checkForUpdates(): void {
	useSubscription(updateStore.checkForUpdate().subscribe());
}

const desktopUpdateButtonLabel = computed(() => {
	if (updateStore.isApplyingUpdate) {
		return t('components.update-available-dialog.restarting');
	}

	if (updateStore.isDownloading) {
		return t('components.update-available-dialog.downloading', { percentage: Math.round(updateStore.downloadProgress) });
	}

	return t('components.update-available-dialog.download-update');
});

function onReleaseSelected(index: number): void {
	telemetry.updateReleaseSelected(index);
}
function runDesktopUpdate() {
	telemetry.updateApplyRequested();
	useSubscription(updateStore.downloadAndApplyUpdate().subscribe());
}
</script>

<style scoped lang="scss">
:deep([data-cy='updatedialog-cy'] .dialog-container-content.dialog-container-content-80) {
	overflow: hidden !important;
}

.update-dialog {
	display: grid;
	grid-template-columns: minmax(10.5rem, 13rem) minmax(0, 1fr);
	gap: 1rem;
	height: 100%;
	min-height: 0;
	overflow: hidden;
}

@media (max-width: 599px) {
	.update-dialog {
		grid-template-columns: minmax(0, 1fr);
		grid-template-rows: 6rem minmax(0, 1fr);
		gap: 0;
	}

	.update-dialog__notes {
		overflow-x: auto;
	}
}

.update-dialog__sidebar {
	display: flex;
	min-width: 0;
	min-height: 0;
	height: 100%;
	overflow: hidden;
}

.update-dialog__sidebar-scroll,
.update-dialog__panel-scroll {
	flex: 1;
	min-height: 0;
}

.update-dialog__sidebar-body {
	padding: 0.75rem;
}

.update-dialog__panel-body {
	padding: 1rem;
}

.update-dialog__tabs {
	align-items: stretch;
	min-height: 0;
}

.update-dialog__tab {
	justify-content: flex-start;
}

.update-dialog__tab-content {
	display: flex;
	flex-direction: column;
	align-items: flex-start;
	gap: 0.35rem;
	width: 100%;
	padding: 0.5rem 0.75rem;
	text-align: left;
}

.update-dialog__tab + .update-dialog__tab {
	margin-top: 0.5rem;
}

.update-dialog__tab-version,
.update-dialog__panel-version {
	font-size: 1rem;
	font-weight: 600;
}

.update-dialog__content {
	display: flex;
	min-width: 0;
	min-height: 0;
	height: 100%;
	overflow: hidden;
}

.update-dialog__panels {
	display: flex;
	flex: 1;
	min-width: 0;
	min-height: 0;
	height: 100%;
	overflow: hidden;
}

.update-dialog__panel {
	min-height: 0;
	height: 100%;
	padding: 0;
	overflow: hidden;
}

.update-dialog__panel-scroll {
	min-height: 0;
	height: 100%;
}

.update-dialog__panel-header {
	display: flex;
	align-items: flex-start;
	justify-content: space-between;
	gap: 1rem;
	margin-bottom: 1rem;
}

.update-dialog__title {
	display: flex;
	flex-direction: column;
	gap: 0.2rem;
}

.update-dialog__title-versions {
	display: flex;
	flex-wrap: wrap;
	gap: 0.6rem;
	font-size: 0.85rem;
	font-weight: 400;
	opacity: 0.8;
}

.update-dialog__title-version + .update-dialog__title-version::before {
	content: '•';
	margin-right: 0.6rem;
}

.update-dialog__notes {
	padding-bottom: 1rem;
}

:deep(.update-dialog__notes h1) {
	display: none;
}

:deep(.update-dialog__notes h3) {
	margin: 0.35rem 0 0.15rem;
	text-align: left;
}

:deep(.update-dialog__notes ul) {
	margin: 0;
	padding: 0 0 0 1rem;
}

:deep(.update-dialog__notes ul + h3) {
	margin-top: 0.45rem;
}

:deep(.update-dialog__notes li) {
	margin: 0;
}

:deep(.update-dialog__notes li > p) {
	margin: 0;
}

:deep(.update-dialog__notes li + li) {
	margin-top: 0.15rem;
}

:deep(.update-dialog__notes p) {
	margin: 0 0 0.6rem;
}

.update-dialog__empty {
	display: grid;
	place-items: center;
	width: 100%;
	padding: 1rem;
	text-align: center;
}

.update-dialog__progress {
	width: 100%;
	margin-bottom: 0.5rem;
}

:deep(.update-dialog__tab .q-tab__content) {
	width: 100%;
	align-items: stretch;
}

:deep(.update-dialog__panels .q-panel),
:deep(.update-dialog__panels .q-tab-panel) {
	height: 100%;
	min-height: 0;
	overflow: hidden;
}
</style>
