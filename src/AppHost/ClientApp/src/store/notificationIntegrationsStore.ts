import { acceptHMRUpdate, defineStore } from 'pinia';
import { reactive, toRefs } from 'vue';
import { catchError, defer, finalize, of, tap } from 'rxjs';
import { cloneDeep } from 'lodash-es';
import { integrationsApi, appriseApi, webhooksApi } from '@api/notificationIntegrations';
import type { SaveAppriseIntegrationRequest, SaveWebhookIntegrationRequest } from '@api/notificationIntegrations';
import { NotificationTransport, type CheckAppriseConnectionRequest, type CheckWebhookConnectionRequest, type NotificationEventDefinition } from '@dto';
import { StoreNames } from '@interfaces';

interface INotificationIntegrationsState {
	events: NotificationEventDefinition[] | null;
	error: string;
	loadingEvents: boolean;
}

export const useNotificationIntegrationsStore = defineStore(StoreNames.NotificationIntegrationsStore, () => {
	const defaultState: INotificationIntegrationsState = { events: null, error: '', loadingEvents: false };
	const state = reactive<INotificationIntegrationsState>(cloneDeep(defaultState));

	const actions = {
		refreshEvents() {
			return defer(() => {
				if (state.loadingEvents) return of();
				state.loadingEvents = true;
				state.error = '';
				return integrationsApi.getEvents().pipe(
					tap((result) => {
						if (result.isSuccess && result.value) state.events = result.value;
						else state.error = result.errors?.map((error) => error.message).join(', ') || 'Unable to load notification events.';
					}),
					catchError(() => {
						state.error = 'Unable to load notification events.';
						return of();
					}),
					finalize(() => { state.loadingEvents = false; }),
				);
			});
		},
		getIntegration(transport: NotificationTransport, id: string) {
			return transport === NotificationTransport.Apprise ? integrationsApi.getApprise(id) : integrationsApi.getWebhook(id);
		},
		saveIntegration(transport: NotificationTransport, id: string | undefined, data: SaveAppriseIntegrationRequest | SaveWebhookIntegrationRequest) {
			const client = clientFor(transport);
			return id ? client.update(id, data) : client.create(data);
		},
		checkConnection(transport: NotificationTransport, data: CheckAppriseConnectionRequest | CheckWebhookConnectionRequest) {
			return clientFor(transport).checkConnection(data);
		},
		deleteIntegration(transport: NotificationTransport, id: string) {
			return clientFor(transport).remove(id);
		},
		$reset() {
			Object.assign(state, cloneDeep(defaultState));
		},
	};

	function clientFor(transport: NotificationTransport) {
		return transport === NotificationTransport.Apprise ? appriseApi : webhooksApi;
	}

	return { ...toRefs(state), ...actions };
});

if (import.meta.hot) {
	import.meta.hot.accept(acceptHMRUpdate(useNotificationIntegrationsStore, import.meta.hot));
}
