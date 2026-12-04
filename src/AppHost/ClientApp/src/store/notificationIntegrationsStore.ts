import { acceptHMRUpdate, defineStore } from 'pinia';
import { reactive, toRefs } from 'vue';
import { catchError, defer, finalize, of, tap, type Observable } from 'rxjs';
import { cloneDeep } from 'lodash-es';
import { integrationApi } from '@api';
import { IntegrationType, type AppriseIntegrationDTO, type WebhookIntegrationDTO, type CheckAppriseConnectionRequest, type CheckWebhookConnectionRequest, type CreateAppriseIntegrationRequest, type CreateWebhookIntegrationRequest, type NotificationEventOption } from '@dto';
import { StoreNames, type ResultDTO } from '@interfaces';

interface INotificationIntegrationsState {
	events: NotificationEventOption[] | null;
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
				return integrationApi.getNotificationEventsEndpoint().pipe(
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
		getIntegration(transport: IntegrationType.Apprise | IntegrationType.Webhook, id: string): Observable<ResultDTO<AppriseIntegrationDTO | WebhookIntegrationDTO>> {
			return transport === IntegrationType.Apprise ? integrationApi.getAppriseIntegrationEndpoint(id) : integrationApi.getWebhookIntegrationEndpoint(id);
		},
		saveIntegration(id: string | undefined, data: CreateAppriseIntegrationRequest | CreateWebhookIntegrationRequest): Observable<ResultDTO<AppriseIntegrationDTO | WebhookIntegrationDTO>> {
			if ('configId' in data) return id ? integrationApi.updateAppriseIntegrationEndpoint(id, data) : integrationApi.createAppriseIntegrationEndpoint(data);
			return id ? integrationApi.updateWebhookIntegrationEndpoint(id, data) : integrationApi.createWebhookIntegrationEndpoint(data);
		},
		checkConnection(data: CheckAppriseConnectionRequest | CheckWebhookConnectionRequest) {
			return 'configId' in data ? integrationApi.checkAppriseConnectionEndpoint(data) : integrationApi.checkWebhookConnectionEndpoint(data);
		},
		deleteIntegration(transport: IntegrationType.Apprise | IntegrationType.Webhook, id: string) {
			return transport === IntegrationType.Apprise ? integrationApi.deleteAppriseIntegrationEndpoint(id) : integrationApi.deleteWebhookIntegrationEndpoint(id);
		},
		$reset() {
			Object.assign(state, cloneDeep(defaultState));
		},
	};

	return { ...toRefs(state), ...actions };
});

if (import.meta.hot) {
	import.meta.hot.accept(acceptHMRUpdate(useNotificationIntegrationsStore, import.meta.hot));
}
