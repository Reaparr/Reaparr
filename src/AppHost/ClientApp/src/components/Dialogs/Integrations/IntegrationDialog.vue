<template>
	<QCardDialog
		:name="DialogType.IntegrationDialog"
		:width="notificationTransport ? '1080px' : '960px'"
		:content-height="notificationTransport ? '80' : '0'"
		persistent
		:close-button="!notificationBusy"
		cy="integration-dialog"
		@opened="open"
		@closed="close">
		<template #title>
			<div
				v-if="isEditMode || stage === 2"
				class="row items-center q-gutter-sm">
				<QImg
					no-spinner
					:src="integrationLogo"
					alt=""
					fit="contain"
					width="32px"
					height="32px" />
				<span>{{ integrationTitle }}</span>
			</div>
			<span v-else>{{ $t('help.settings.integrations.choose-title') }}</span>
		</template>
		<template #default>
			<div
				v-if="notificationTransport && !notificationStore.events"
				class="q-pa-sm">
				<QAlert
					v-if="notificationStore.error"
					type="error"
					role="alert">
					{{ notificationStore.error }}
				</QAlert>
				<BaseButton
					:label="$t('general.commands.retry')"
					:loading="notificationStore.loadingEvents"
					:disable="notificationStore.loadingEvents"
					data-cy="notification-retry-events"
					@click="loadNotificationEvents" />
			</div>
			<div
				v-if="!store.detail && stage === 1"
				class="row q-col-gutter-md q-pa-sm">
				<div
					v-for="integrationType in integrationChoices"
					:key="integrationType.type"
					class="col-12 col-sm-6">
					<QCard
						tag="button"
						type="button"
						flat
						bordered
						class="integration-choice q-ma-md red-glow-hover"
						:data-cy="`integration-type-${integrationType.type.toLowerCase()}`"
						@click="integrationType.select()">
						<QCardSection class="text-center">
							<QImg
								no-spinner
								:src="integrationType.icon"
								alt=""
								fit="contain"
								width="64px"
								height="64px" />
							<div class="text-h6 q-mt-sm">
								{{ integrationType.type }}
							</div>
						</QCardSection>
					</QCard>
				</div>
			</div>
			<QAlert v-else-if="notificationError" type="error" role="alert">
				{{ notificationError }}
			</QAlert>
			<NotificationIntegrationForm
				v-else-if="notificationTransport && (!isEditMode || notificationItem)"
				ref="notificationForm"
				:transport="notificationTransport"
				:item="notificationItem"
				:events="notificationStore.events"
				@saved="notificationChanged" />
			<QForm
				v-else-if="!notificationTransport"
				class="q-gutter-md"
				@submit="save">
				<QAlert
					v-if="store.testResult"
					:type="store.testResult.result === TestConnectionStatus.Success ? 'success' : 'error'">
					<div>
						{{
							store.testResult.result === TestConnectionStatus.Success ? $t('help.settings.integrations.test-success') : $t('help.settings.integrations.test-failed')
						}}
					</div>
					<div class="text-caption">
						{{ formatTestDetails() }}
					</div>
				</QAlert>
				<QAlert
					v-if="store.saveError"
					type="error"
					data-cy="integration-save-error">
					{{ formatErrorResponse(store.saveError) }}
				</QAlert>
				<!-- Display Name -->
				<HelpRow
					:label="integrationHelp.displayName.label"
					:title="integrationHelp.displayName.title"
					:text="integrationHelp.displayName.text"
					align="start">
					<QInput
						v-model="store.draft.name"
						data-cy="integration-name"
						:hint="integrationHelp.displayName.hint"
						hide-bottom-space
						:rules="requiredRules" />
				</HelpRow>
				<!-- Base URL -->
				<HelpRow
					:label="integrationHelp.baseUrl.label"
					:title="integrationHelp.baseUrl.title"
					:text="integrationHelp.baseUrl.text"
					align="start">
					<QInput
						v-model="store.draft.url"
						:hint="integrationHelp.baseUrl.hint"
						data-cy="integration-base-url"
						hide-bottom-space
						:rules="baseUrlRules" />
				</HelpRow>
				<!-- API Key -->
				<HelpRow
					:label="integrationHelp.apiKey.label"
					:title="integrationHelp.apiKey.title"
					:text="integrationHelp.apiKey.text"
					align="start">
					<ApiKeyInputField
						v-model="store.draft.apiKey"
						cy="integration-arr-key"
						:hint="integrationHelp.apiKey.hint"
						:rules="requiredRules" />
				</HelpRow>
				<!-- Category -->
				<HelpRow
					:label="integrationHelp.category.label"
					:title="integrationHelp.category.title"
					:text="integrationHelp.category.text"
					align="start">
					<QInput
						v-model="store.draft.category"
						data-cy="integration-category"
						:hint="integrationHelp.category.hint"
						hide-bottom-space
						:rules="categoryRules" />
				</HelpRow>
				<!-- Download Folder -->
				<HelpRow
					:label="integrationHelp.downloadFolder.label"
					:title="integrationHelp.downloadFolder.title"
					:text="integrationHelp.downloadFolder.text"
					align="start">
					<QSelect
						v-model="store.draft.downloadFolderId"
						:options="downloadFolders"
						option-label="displayName"
						option-value="id"
						emit-value
						map-options
						:dense="false"
						data-cy="integration-download-folder"
						:rules="requiredRules"
						@virtual-scroll="positionFolderMenu">
						<template #option="scope">
							<QItem v-bind="scope.itemProps">
								<QItemSection>
									<QItemLabel>
										{{ scope.opt.displayName }}
									</QItemLabel>
									<QItemLabel caption>
										{{ scope.opt.directory }}
									</QItemLabel>
								</QItemSection>
							</QItem>
						</template>
					</QSelect>
				</HelpRow>
			</QForm>
		</template>
		<!-- Actions -->
		<template #actions>
			<QRow
				v-if="store.detail || stage === 2"
				gutter="md">
				<QCol
					v-if="isEditMode && (!notificationTransport || notificationItem)"
					class="col-12 col-sm">
					<DeleteButton
						block
						cy="integration-delete"
						:loading="notificationTransport ? deletingNotification : store.isDeleting"
						@click="openDeleteDialog" />
				</QCol>
				<QCol class="col-12 col-sm">
					<BaseButton
						block
						icon="mdi-cloud-search-outline"
						:label="$t('general.commands.check-connection')"
						:loading="notificationTransport ? notificationForm?.checkingConnection : store.isTesting"
						:disable="notificationTransport ? notificationBusy || !notificationForm : !store.isDraftValid"
						data-cy="integration-test"
						@click="notificationTransport ? notificationForm?.checkConnection() : test()" />
				</QCol>
				<QCol v-if="!notificationTransport" class="col-12 col-sm">
					<BaseButton
						:label="setupLabel"
						block
						icon="mdi-cog-sync"
						:disable="store.isSetupDisabled"
						:loading="(isSavingForSetup && store.isSaving) || store.isSettingUp"
						data-cy="integration-setup"
						@click="setup" />
				</QCol>
				<QCol class="col-12 col-sm">
					<SaveButton
						block
						label="Save"
						:loading="notificationTransport ? notificationForm?.saving : store.isSaving && !isSavingForSetup"
						:disable="notificationTransport ? notificationBusy || !notificationStore.events || !notificationForm : !store.isDraftValid"
						data-cy="integration-save"
						@click="notificationTransport ? notificationForm?.submit() : save()" />
				</QCol>
			</QRow>
		</template>
	</QCardDialog>

	<ConfirmationDialog
		:name="DialogType.IntegrationDeleteConfirmationDialog"
		:title="$t('confirmation.delete-integration.title', { name: notificationItem?.displayName ?? store.detail?.name ?? '' })"
		:text="deleteText"
		:warning="notificationTransport ? '' : $t('confirmation.delete-integration.warning', { type: store.detail?.type ?? '' })"
		:error-message="deleteError"
		:confirm-label="$t('general.commands.delete')"
		:confirm-loading="notificationTransport ? deletingNotification : store.isDeleting"
		:disable-cancel="notificationTransport ? deletingNotification : store.isDeleting"
		@confirm="deleteIntegration" />
</template>

<script setup lang="ts">
import { get, set } from '@vueuse/core';
import { useSubscription } from '@vueuse/rxjs';
import type { QSelectProps } from 'quasar';
import { finalize, Subject, takeUntil } from 'rxjs';
import { FolderType, IntegrationType, TestConnectionStatus, type IntegrationSummary, type AppriseIntegrationDTO, type WebhookIntegrationDTO } from '@dto';
import { DialogType } from '@enums';
import { useDialogStore, useFolderPathStore, useIntegrationStore, useNotificationIntegrationsStore } from '@store';
import { formatErrorResponse } from '@composables/common';

const emit = defineEmits<{ (e: 'notifications-changed'): void }>();
const integrationTypes = [
	{ type: IntegrationType.Sonarr, icon: '/img/logo/sonarr.svg' },
	{ type: IntegrationType.Radarr, icon: '/img/logo/radarr.svg' },
] as const;
const integrationChoices = [
	...integrationTypes.map(({ type, icon }) => ({ type, icon, select: () => selectType(type) })),
	{ type: IntegrationType.Apprise, icon: '/img/logo/apprise.svg', select: () => selectNotification(IntegrationType.Apprise) },
	{ type: IntegrationType.Webhook, icon: '/img/logo/webhook.svg', select: () => selectNotification(IntegrationType.Webhook) },
];
const requiredRules = [(value: string | number) => (typeof value === 'number' ? value > 0 : Boolean(value?.trim())) || 'Required'];
const baseUrlRules = [
	...requiredRules,
	(value: string) => store.isHttpUrl(value) || 'URL must be an absolute http/https URL.',
	(value: string) => store.isUrlUnique(value)
		|| $t('help.settings.integrations.validation.base-url-unique', { type: store.draft.type }),
];
const categoryRules = [
	...requiredRules,
	(value: string) => store.isCategoryUnique(value)
		|| $t('help.settings.integrations.validation.category-unique', { type: store.draft.type }),
];

const stage = ref(1);
const isEditMode = ref(false);
const isSavingForSetup = ref(false);
const notificationTransport = ref<IntegrationType.Apprise | IntegrationType.Webhook | null>(null);
const notificationItem = shallowRef<AppriseIntegrationDTO | WebhookIntegrationDTO | null>(null);
const notificationError = ref('');
const deleteError = ref('');
const notificationDetailInvalidated = new Subject<void>();
const notificationForm = useTemplateRef<{ submit: () => void; checkConnection: () => Promise<void>; saving: boolean; checkingConnection: boolean }>('notificationForm');
const deletingNotification = ref(false);
const notificationBusy = computed(() => get(deletingNotification) || Boolean(get(notificationForm)?.saving || get(notificationForm)?.checkingConnection));

const telemetry = useTelemetry();
const store = useIntegrationStore();
const dialogStore = useDialogStore();
const folderPathStore = useFolderPathStore();
const notificationStore = useNotificationIntegrationsStore();
const downloadFolders = computed(() => folderPathStore.folderPaths.filter((folderPath) => folderPath.folderType === FolderType.DownloadFolder));
const positionFolderMenu: QSelectProps['onVirtualScroll'] = ({ index, ref: select }) => {
	if (index === 0 || get(downloadFolders)[index]?.id === store.draft.downloadFolderId) {
		select.updateMenuPosition();
	}
};
const integrationLogo = computed(() => integrationChoices.find(({ type }) => type === (get(notificationTransport) ?? store.draft.type))?.icon ?? '');
const setupLabel = computed(() => store.shouldSaveBeforeSetup ? $t('help.settings.integrations.save-and-setup') : 'Setup');
const deleteText = computed(() => get(notificationTransport)
	? $t('help.settings.integrations.notifications.delete-text')
	: $t('confirmation.delete-integration.text'));
const integrationTitle = computed(() => {
	const transport = get(notificationTransport);
	if (transport) return get(isEditMode)
		? $t('help.settings.integrations.notifications.edit-title', { transport })
		: $t('help.settings.integrations.notifications.add-title', { transport });
	if (store.draft.type === IntegrationType.Radarr) {
		return get(isEditMode) ? $t('help.settings.integrations.radarr.edit-title') : $t('help.settings.integrations.radarr.add-title');
	}

	return get(isEditMode) ? $t('help.settings.integrations.sonarr.edit-title') : $t('help.settings.integrations.sonarr.add-title');
});
const integrationHelp = computed(() => {
	if (store.draft.type === IntegrationType.Radarr) {
		return {
			displayName: {
				label: $t('help.settings.integrations.radarr.display-name.label'),
				title: $t('help.settings.integrations.radarr.display-name.title'),
				text: $t('help.settings.integrations.radarr.display-name.text'),
				hint: $t('help.settings.integrations.radarr.display-name.hint'),
			},
			baseUrl: {
				label: $t('help.settings.integrations.radarr.base-url-input.label'),
				title: $t('help.settings.integrations.radarr.base-url-input.title'),
				text: $t('help.settings.integrations.radarr.base-url-input.text'),
				hint: $t('help.settings.integrations.radarr.base-url-input.hint'),
			},
			apiKey: {
				label: $t('help.settings.integrations.radarr.api-key-input.label'),
				title: $t('help.settings.integrations.radarr.api-key-input.title'),
				text: $t('help.settings.integrations.radarr.api-key-input.text'),
				hint: $t('help.settings.integrations.radarr.api-key-input.hint'),
			},
			category: {
				label: $t('help.settings.integrations.radarr.category.label'),
				title: $t('help.settings.integrations.radarr.category.title'),
				text: $t('help.settings.integrations.radarr.category.text'),
				hint: $t('help.settings.integrations.radarr.category.hint'),
			},
			downloadFolder: {
				label: $t('help.settings.integrations.radarr.download-folder.label'),
				title: $t('help.settings.integrations.radarr.download-folder.title'),
				text: $t('help.settings.integrations.radarr.download-folder.text'),
			},
		};
	}

	return {
		displayName: {
			label: $t('help.settings.integrations.sonarr.display-name.label'),
			title: $t('help.settings.integrations.sonarr.display-name.title'),
			text: $t('help.settings.integrations.sonarr.display-name.text'),
			hint: $t('help.settings.integrations.sonarr.display-name.hint'),
		},
		baseUrl: {
			label: $t('help.settings.integrations.sonarr.base-url-input.label'),
			title: $t('help.settings.integrations.sonarr.base-url-input.title'),
			text: $t('help.settings.integrations.sonarr.base-url-input.text'),
			hint: $t('help.settings.integrations.sonarr.base-url-input.hint'),
		},
		apiKey: {
			label: $t('help.settings.integrations.sonarr.api-key-input.label'),
			title: $t('help.settings.integrations.sonarr.api-key-input.title'),
			text: $t('help.settings.integrations.sonarr.api-key-input.text'),
			hint: $t('help.settings.integrations.sonarr.api-key-input.hint'),
		},
		category: {
			label: $t('help.settings.integrations.sonarr.category.label'),
			title: $t('help.settings.integrations.sonarr.category.title'),
			text: $t('help.settings.integrations.sonarr.category.text'),
			hint: $t('help.settings.integrations.sonarr.category.hint'),
		},
		downloadFolder: {
			label: $t('help.settings.integrations.sonarr.download-folder.label'),
			title: $t('help.settings.integrations.sonarr.download-folder.title'),
			text: $t('help.settings.integrations.sonarr.download-folder.text'),
		},
	};
});

function open(event: unknown): void {
	notificationDetailInvalidated.next();
	const item = event as IntegrationSummary | null;
	set(notificationError, '');
	if (item?.type === IntegrationType.Apprise || item?.type === IntegrationType.Webhook) {
		const transport = item.type;
		set(notificationItem, null);
		set(isEditMode, true);
		selectNotification(transport);
		useSubscription(notificationStore.getIntegration(transport, item.id).pipe(takeUntil(notificationDetailInvalidated)).subscribe({
			next: (result) => {
				if (result.isSuccess && result.value) set(notificationItem, result.value);
				else set(notificationError, $t('help.settings.integrations.notifications.load-failed'));
			},
			error: () => set(notificationError, $t('help.settings.integrations.notifications.load-failed')),
		}));
		return;
	}
	const integration = item;
	if (integration) telemetry.integrationOpened(integration);
	set(isSavingForSetup, false);
	set(isEditMode, Boolean(integration));
	set(stage, integration ? 2 : 1);
	if (integration) useSubscription(store.openEdit(integration).subscribe());
	else store.openAdd();
}
function openDeleteDialog(): void {
	set(deleteError, '');
	dialogStore.openDialog(DialogType.IntegrationDeleteConfirmationDialog);
}
function deleteIntegration() {
	const notification = get(notificationItem);
	const transport = get(notificationTransport);
	if (transport && notification) {
		if (get(deletingNotification)) return;
		set(deletingNotification, true);
		useSubscription(notificationStore.deleteIntegration(transport, notification.id).pipe(finalize(() => set(deletingNotification, false))).subscribe({
			next: (result) => {
				if (!result.isSuccess) {
					showErrorNotification($t('help.settings.integrations.notifications.delete-failed'));
					return;
				}
				dialogStore.closeDialog(DialogType.IntegrationDeleteConfirmationDialog);
				notificationChanged();
			},
			error: () => showErrorNotification($t('help.settings.integrations.notifications.delete-failed')),
		}));
		return;
	}
	const integration = store.detail;
	if (!integration) return;
	set(deleteError, '');
	telemetry.integrationDeleteRequested(integration);
	useSubscription(store.delete().subscribe((result) => {
		if (!result?.isSuccess) {
			set(deleteError, $t('confirmation.delete-integration.unconfirmed', { name: integration.name }));
			return;
		}
		dialogStore.closeDialog(DialogType.IntegrationDeleteConfirmationDialog);
		dialogStore.closeDialog(DialogType.IntegrationDialog);
		useSubscription(store.refresh().subscribe());
	}));
}
function selectType(type: IntegrationType): void {
	store.openAdd(type);
	set(stage, 2);
}
function selectNotification(transport: IntegrationType.Apprise | IntegrationType.Webhook): void {
	set(notificationTransport, transport);
	set(stage, 2);
	if (!notificationStore.events && !notificationStore.error) loadNotificationEvents();
}
function loadNotificationEvents(): void {
	useSubscription(notificationStore.refreshEvents().subscribe());
}
function notificationChanged(): void {
	dialogStore.closeDialog(DialogType.IntegrationDialog);
	emit('notifications-changed');
}
function formatTestDetails(): string {
	if (!store.testResult) return '';

	return [
		store.testResult.result !== TestConnectionStatus.Success ? $t('help.settings.integrations.test-url', { url: store.draft.url }) : null,
		store.testResult.httpStatusCode ? `HTTP ${store.testResult.httpStatusCode}` : null,
		store.testResult.errorMessage,
		new Date(store.testResult.testedAt).toLocaleString(),
	].filter(Boolean).join(' · ');
}
function test(): void {
	if (!store.isDraftValid) return;
	telemetry.integrationTestRequested(store.draft.type, store.detail);
	useSubscription(store.test().subscribe());
}
function save(): void {
	if (!store.isDraftValid) return;
	telemetry.integrationSaveRequested(store.draft.type, store.detail);
	set(isSavingForSetup, false);
	useSubscription(store.save().subscribe((result) => {
		if (result?.isSuccess && result.value) dialogStore.closeDialog(DialogType.IntegrationDialog);
	}));
}
function setup(): void {
	if (store.isSetupDisabled) return;
	telemetry.integrationSetupRequested(store.draft.type, store.detail, store.shouldSaveBeforeSetup);
	if (store.shouldSaveBeforeSetup) {
		set(isSavingForSetup, true);
		useSubscription(store.save().subscribe((result) => {
			set(isSavingForSetup, false);
			if (!result?.isSuccess || !result.value) return;
			dialogStore.openIntegrationSetupDialog(true);
			useSubscription(store.setupIntegration().subscribe());
		}));
		return;
	}

	dialogStore.openIntegrationSetupDialog();
	useSubscription(store.setupIntegration().subscribe());
}
function close(): void {
	notificationDetailInvalidated.next();
	set(notificationTransport, null);
	set(notificationItem, null);
	set(stage, 1);
	set(isEditMode, false);
	set(isSavingForSetup, false);
	store.close();
	dialogStore.closeDialog(DialogType.IntegrationDialog);
}
</script>

<style scoped lang="scss">
.integration-choice {
	inline-size: calc(100% - 32px);
	color: inherit;
	cursor: pointer;
}

.integration-choice:focus-visible {
	outline: 2px solid currentColor;
	outline-offset: 3px;
}
</style>
