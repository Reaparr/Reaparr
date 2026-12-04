<template>
	<QTabs v-model="tab" align="left" no-caps active-color="primary" :aria-label="$t('help.settings.integrations.notifications.notification-settings')">
		<QTab id="notification-connection-tab" name="connection" icon="mdi-connection" :label="$t('help.settings.integrations.notifications.connection')" />
		<QTab id="notification-events-tab" name="events" icon="mdi-bell-check-outline" :label="$t('help.settings.integrations.notifications.events')" />
	</QTabs>
	<QSeparator />
	<QAlert v-if="formError" type="error" role="alert" class="q-mt-sm">
		{{ formError }}
	</QAlert>
	<QAlert v-if="connectionMessage" type="success" role="status" class="q-mt-sm">
		{{ connectionMessage }}
	</QAlert>
	<QForm ref="form" class="q-pa-sm" @submit="save" @validation-error="tab = 'connection'">
		<div v-show="tab === 'connection'" role="tabpanel" aria-labelledby="notification-connection-tab">
			<div class="row q-col-gutter-md items-center">
				<div class="col">
					<QInput v-model="draft.displayName" outlined name="displayName" autocomplete="off" :label="$t('help.settings.integrations.notifications.display-name')" data-cy="notification-display-name" :rules="[required]" />
				</div>
				<div class="col-auto self-start q-pt-lg">
					<QToggle v-model="draft.enabled" :label="$t('general.commands.enabled')" />
				</div>
			</div>
			<QInput v-model="draft.url" outlined type="url" name="url" autocomplete="off" :label="isApprise ? $t('help.settings.integrations.notifications.apprise-url') : $t('help.settings.integrations.notifications.webhook-url')" data-cy="notification-url" :rules="[required]" />
			<div v-if="isApprise" class="row q-col-gutter-md">
				<div class="col-12 col-sm-6">
					<QInput v-model="draft.configId" outlined name="configId" autocomplete="off" spellcheck="false" :label="$t('help.settings.integrations.notifications.config-id')" data-cy="notification-config-id" :rules="[required]" />
				</div>
				<div class="col-12 col-sm-6">
					<QInput v-model="draft.tag" outlined name="tag" autocomplete="off" :label="$t('help.settings.integrations.notifications.tag')" data-cy="notification-tag" />
				</div>
			</div>
			<QSeparator class="q-my-md" />
			<div class="row items-center q-gutter-sm q-mb-sm text-subtitle1">
				<QIcon name="mdi-lock-outline" aria-hidden="true" />
				<span>{{ $t('help.settings.integrations.notifications.secret-header') }}</span>
			</div>
			<div class="row q-col-gutter-md">
				<div class="col-12 col-sm-6">
					<QInput v-model="draft.headerName" outlined name="headerName" autocomplete="off" spellcheck="false" :label="$t('help.settings.integrations.notifications.header-name')" data-cy="notification-header-name" :disable="draft.clearSecret" />
				</div>
				<div class="col-12 col-sm-6">
					<QInput v-model="draft.headerValue" outlined name="headerValue" autocomplete="off" :label="$t('help.settings.integrations.notifications.header-value')" data-cy="notification-header-value" type="password" :disable="draft.clearSecret" />
				</div>
			</div>
			<QCheckbox v-if="item?.headerValue" v-model="draft.clearSecret" :label="$t('help.settings.integrations.notifications.clear-secret')" data-cy="notification-clear-secret" />
		</div>
		<div v-show="tab === 'events'" role="tabpanel" aria-labelledby="notification-events-tab">
			<p class="text-body2 q-my-md">
				{{ $t('help.settings.integrations.notifications.events-help') }}
			</p>
			<div class="notification-categories">
				<fieldset v-for="(categoryEvents, category) in groupedEvents" :key="category" class="notification-category">
					<legend class="text-subtitle2 q-px-xs">
						<QIcon :name="categoryIcons[category] ?? 'mdi-bell-outline'" size="20px" class="q-mr-xs" aria-hidden="true" />
						{{ category }}
					</legend>
					<label class="row items-center q-gutter-sm q-px-sm q-py-xs cursor-pointer">
						<input
							type="checkbox"
							:checked="categoryEvents.every(isEnabled)"
							:indeterminate.prop="categoryEvents.some(isEnabled) && !categoryEvents.every(isEnabled)"
							:data-cy="`notification-category-${category}`"
							:aria-label="$t('help.settings.integrations.notifications.select-category', { category })"
							@change="setEvents(categoryEvents, ($event.target as HTMLInputElement).checked)">
						<span class="text-weight-medium">{{ $t('help.settings.integrations.notifications.select-all') }}</span>
					</label>
					<QSeparator class="q-mb-xs" />
					<QCheckbox
						v-for="event in categoryEvents"
						:key="event.eventType"
						:model-value="isEnabled(event)"
						:label="event.title"
						:data-cy="`notification-event-${event.eventType}`"
						class="flex"
						@update:model-value="setEvents([event], $event)" />
				</fieldset>
			</div>
		</div>
	</QForm>
</template>

<script setup lang="ts">
import { get, set } from '@vueuse/core';
import { useSubscription } from '@vueuse/rxjs';
import { finalize } from 'rxjs';
import { useNotificationIntegrationsStore } from '@store';
import { IntegrationType, type NotificationEventOption, type AppriseIntegrationDTO, type WebhookIntegrationDTO } from '@dto';
import { groupBy, sortBy } from 'lodash-es';
import type { QForm } from 'quasar';

const props = defineProps<{
	transport: IntegrationType.Apprise | IntegrationType.Webhook;
	item: AppriseIntegrationDTO | WebhookIntegrationDTO | null;
	events: NotificationEventOption[] | null;
}>();
const emit = defineEmits<{ (e: 'saved'): void }>();
const saving = ref(false);
const checkingConnection = ref(false);
const formError = ref('');
const connectionMessage = ref('');
const tab = ref<'connection' | 'events'>('connection');
const form = useTemplateRef<QForm>('form');
const draft = reactive({
	displayName: '',
	enabled: true,
	url: '',
	headerName: '',
	headerValue: '',
	clearSecret: false,
	configId: '',
	tag: '',
});
const disabledEvents = reactive(new Set<NotificationEventOption['eventType']>());
watch(() => props.item, (item) => {
	draft.displayName = item?.displayName ?? '';
	draft.enabled = item?.enabled ?? true;
	draft.url = item?.url ?? '';
	draft.headerName = item?.headerName ?? '';
	draft.headerValue = item?.headerValue ?? '';
	draft.clearSecret = false;
	draft.configId = item && 'configId' in item ? item.configId ?? '' : '';
	draft.tag = item && 'tag' in item ? item.tag ?? '' : '';
	disabledEvents.clear();
	for (const event of item?.disabledEvents ?? []) disabledEvents.add(event);
}, { immediate: true });
const isApprise = computed(() => props.transport === IntegrationType.Apprise);
const categoryIcons: Record<string, string> = {
	Downloads: 'mdi-download-outline',
	'Plex Library': 'mdi-bookshelf',
	'Plex Server': 'mdi-server',
	'Plex Account': 'mdi-account-outline',
	Integrations: 'mdi-connection',
	Reaparr: 'mdi-power',
	Storage: 'mdi-harddisk',
};
const categoryOrder = Object.keys(categoryIcons);
const groupedEvents = computed(() => Object.fromEntries(sortBy(
	Object.entries(groupBy(props.events ?? [], (e) => e.category)),
	([category]) => {
		const index = categoryOrder.indexOf(category);
		return index === -1 ? categoryOrder.length : index;
	},
)));
const { t } = useI18n();
const required = (value: string) => Boolean(value?.trim()) || t('help.settings.integrations.notifications.required');
const notificationStore = useNotificationIntegrationsStore();

function isEnabled(event: NotificationEventOption): boolean {
	return !disabledEvents.has(event.eventType);
}

function setEvents(events: NotificationEventOption[], enabled: boolean): void {
	for (const { eventType } of events) {
		if (enabled) disabledEvents.delete(eventType);
		else disabledEvents.add(eventType);
	}
}

function savePayload() {
	return {
		...connectionPayload(),
		displayName: draft.displayName,
		enabled: draft.enabled,
		disabledEvents: props.events?.filter((event) => !isEnabled(event)).map((event) => event.eventType) ?? [],
	};
}

function connectionPayload() {
	const connection = {
		url: draft.url,
		headerName: draft.clearSecret ? null : draft.headerName || null,
		headerValue: draft.clearSecret ? null : draft.headerValue || null,
	};
	return get(isApprise)
		? { ...connection, configId: draft.configId, tag: draft.tag || null }
		: connection;
}

async function checkConnection() {
	const currentForm = get(form);
	if (!currentForm || get(checkingConnection) || get(saving)) return;
	set(checkingConnection, true);
	set(formError, '');
	set(connectionMessage, '');
	if (!await currentForm.validate()) {
		set(checkingConnection, false);
		set(tab, 'connection');
		return;
	}
	const request = notificationStore.checkConnection(connectionPayload());
	useSubscription(request.pipe(finalize(() => set(checkingConnection, false))).subscribe({
		next: (result) => {
			if (result.isSuccess && result.value) set(connectionMessage, result.value.message);
			else set(formError, result.errors?.map((error) => error.message).join(', ') || t('help.settings.integrations.notifications.check-failed'));
		},
		error: (error) => set(formError, String(error)),
	}));
}
function save() {
	if (get(saving) || get(checkingConnection) || !props.events) return;
	set(saving, true);
	set(formError, '');
	set(connectionMessage, '');
	const request = notificationStore.saveIntegration(props.item?.id, savePayload());
	useSubscription(request.pipe(finalize(() => set(saving, false))).subscribe({
		next: (result) => {
			if (!result.isSuccess || !result.value) {
				set(formError, result.errors?.map((error) => error.message).join(', ') || t('help.settings.integrations.notifications.save-failed'));
				return;
			}
			emit('saved');
		},
		error: (error) => set(formError, String(error)),
	}));
}
defineExpose({ submit: () => get(form)?.submit(), checkConnection, saving, checkingConnection });
</script>

<style scoped lang="scss">
.notification-categories {
	display: grid;
	grid-template-columns: minmax(0, 1fr);
	gap: 1rem;
	align-items: start;
}

.notification-category {
	min-inline-size: 0;
	margin: 0;
	padding: 0.5rem;
	border: 1px solid rgba(127, 127, 127, 0.5);
	border-radius: 8px;
}

.notification-category input {
	inline-size: 1.125rem;
	block-size: 1.125rem;
	accent-color: var(--q-primary);
}

@media (min-width: 700px) {
	.notification-categories {
		grid-template-columns: repeat(2, minmax(0, 1fr));
	}
}
</style>
