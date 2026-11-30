import type { BaseResultDTO, CheckAppriseConnectionRequest, CheckWebhookConnectionRequest, NotificationEventDefinition, NotificationIntegrationDTO, NotificationTestAcknowledgment } from './generated/data-contracts';
import { apiCheckPipe, axiosObservable } from './base';

export interface SaveAppriseIntegrationRequest {
	displayName: string;
	enabled: boolean;
	url: string;
	headerName: string | null;
	headerValue: string | null;
	configId: string;
	tag: string | null;
	disabledEvents: string[];
}

export interface SaveWebhookIntegrationRequest {
	displayName: string;
	enabled: boolean;
	url: string;
	headerName: string | null;
	headerValue: string | null;
	disabledEvents: string[];
}

export const integrationsApi = {
	getEvents: () => axiosObservable<NotificationEventDefinition[]>({ url: '/api/Integration/NotificationEvents', method: 'GET', responseType: 'json' }).pipe(apiCheckPipe<NotificationEventDefinition[]>),
	getApprise: (id: string) => axiosObservable<NotificationIntegrationDTO>({ url: `/api/Integration/Apprise/${id}`, method: 'GET', responseType: 'json' }).pipe(apiCheckPipe<NotificationIntegrationDTO>),
	getWebhook: (id: string) => axiosObservable<NotificationIntegrationDTO>({ url: `/api/Integration/Webhooks/${id}`, method: 'GET', responseType: 'json' }).pipe(apiCheckPipe<NotificationIntegrationDTO>),
};

function notificationClient(transport: 'Apprise' | 'Webhook') {
	const path = transport === 'Apprise' ? 'Apprise' : 'Webhooks';
	const url = `/api/Integration/${path}`;
	return {
		create: (data: SaveAppriseIntegrationRequest | SaveWebhookIntegrationRequest) => axiosObservable<NotificationIntegrationDTO>({ url, method: 'POST', data, responseType: 'json' }).pipe(apiCheckPipe<NotificationIntegrationDTO>),
		update: (id: string, data: SaveAppriseIntegrationRequest | SaveWebhookIntegrationRequest) => axiosObservable<NotificationIntegrationDTO>({ url: `${url}/${id}`, method: 'PUT', data, responseType: 'json' }).pipe(apiCheckPipe<NotificationIntegrationDTO>),
		remove: (id: string) => axiosObservable<BaseResultDTO>({ url: `${url}/${id}`, method: 'DELETE' }).pipe(apiCheckPipe<BaseResultDTO>),
		checkConnection: (data: CheckAppriseConnectionRequest | CheckWebhookConnectionRequest) => axiosObservable<NotificationTestAcknowledgment>({ url: `${url}/Connection`, method: 'POST', data, responseType: 'json' }).pipe(apiCheckPipe<NotificationTestAcknowledgment>),
	};
}

export const appriseApi = notificationClient('Apprise');
export const webhooksApi = notificationClient('Webhook');
