/* eslint-disable */
/* tslint:disable */
// @ts-nocheck
/*
 * ---------------------------------------------------------------
 * ## THIS FILE WAS GENERATED VIA SWAGGER-TYPESCRIPT-API        ##
 * ##                                                           ##
 * ## AUTHOR: acacode                                           ##
 * ## SOURCE: https://github.com/acacode/swagger-typescript-api ##
 * ---------------------------------------------------------------
 */

import type { RequestParams } from "./http-client";
import { ContentType } from "./http-client";

import type {
  AppriseIntegrationDTO,
  BaseResultDTO,
  CheckAppriseConnectionRequest,
  CheckWebhookConnectionRequest,
  CreateAppriseIntegrationRequest,
  CreateRadarrIntegrationRequest,
  CreateSonarrIntegrationRequest,
  CreateWebhookIntegrationRequest,
  IntegrationSummary,
  NotificationEventOption,
  NotificationTestAcknowledgment,
  RadarrIntegrationDTO,
  SonarrIntegrationDTO,
  TestConnectionToRadarrEndpointResponse,
  TestConnectionToSonarrEndpointResponse,
  UpdateAppriseIntegrationRequest,
  UpdateRadarrIntegrationRequest,
  UpdateSonarrIntegrationRequest,
  UpdateWebhookIntegrationRequest,
  WebhookIntegrationDTO,
} from "./data-contracts";

import { apiCheckPipe, axiosObservable } from "@api/base";
import queryString from "query-string";

export class Integration {
  /**
   * No description
   * * @tags Integration
   * @name GetIntegrationsEndpoint
   * @request GET:/api/Integration
   * @secure
   */
  getIntegrationsEndpoint = (params: RequestParams = {}) =>
    axiosObservable<IntegrationSummary[]>({
      url: `/api/Integration`,
      method: "GET",
      secure: true,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<IntegrationSummary[]>);

  /**
   * No description
   * * @tags Integration
   * @name CreateAppriseIntegrationEndpoint
   * @request POST:/api/Integration/Apprise
   * @secure
   */
  createAppriseIntegrationEndpoint = (
    data: CreateAppriseIntegrationRequest,
    params: RequestParams = {},
  ) =>
    axiosObservable<AppriseIntegrationDTO>({
      url: `/api/Integration/Apprise`,
      method: "POST",
      data: data,
      secure: true,
      type: ContentType.Json,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<AppriseIntegrationDTO>);

  /**
   * No description
   * * @tags Integration
   * @name CheckAppriseConnectionEndpoint
   * @request POST:/api/Integration/Apprise/Connection
   * @secure
   */
  checkAppriseConnectionEndpoint = (
    data: CheckAppriseConnectionRequest,
    params: RequestParams = {},
  ) =>
    axiosObservable<NotificationTestAcknowledgment>({
      url: `/api/Integration/Apprise/Connection`,
      method: "POST",
      data: data,
      secure: true,
      type: ContentType.Json,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<NotificationTestAcknowledgment>);

  /**
   * No description
   * * @tags Integration
   * @name DeleteAppriseIntegrationEndpoint
   * @request DELETE:/api/Integration/Apprise/{integrationId}
   * @secure
   */
  deleteAppriseIntegrationEndpoint = (
    integrationId: string,
    params: RequestParams = {},
  ) =>
    axiosObservable<void>({
      url: `/api/Integration/Apprise/${integrationId}`,
      method: "DELETE",
      secure: true,
      ...params,
    }).pipe(apiCheckPipe<void>);

  /**
   * No description
   * * @tags Integration
   * @name GetAppriseIntegrationEndpoint
   * @request GET:/api/Integration/Apprise/{integrationId}
   * @secure
   */
  getAppriseIntegrationEndpoint = (
    integrationId: string,
    params: RequestParams = {},
  ) =>
    axiosObservable<AppriseIntegrationDTO>({
      url: `/api/Integration/Apprise/${integrationId}`,
      method: "GET",
      secure: true,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<AppriseIntegrationDTO>);

  /**
   * No description
   * * @tags Integration
   * @name UpdateAppriseIntegrationEndpoint
   * @request PUT:/api/Integration/Apprise/{integrationId}
   * @secure
   */
  updateAppriseIntegrationEndpoint = (
    integrationId: string,
    data: UpdateAppriseIntegrationRequest,
    params: RequestParams = {},
  ) =>
    axiosObservable<AppriseIntegrationDTO>({
      url: `/api/Integration/Apprise/${integrationId}`,
      method: "PUT",
      data: data,
      secure: true,
      type: ContentType.Json,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<AppriseIntegrationDTO>);

  /**
   * No description
   * * @tags Integration
   * @name TestAppriseIntegrationEndpoint
   * @request POST:/api/Integration/Apprise/{integrationId}/Test
   * @secure
   */
  testAppriseIntegrationEndpoint = (
    integrationId: string,
    params: RequestParams = {},
  ) =>
    axiosObservable<NotificationTestAcknowledgment>({
      url: `/api/Integration/Apprise/${integrationId}/Test`,
      method: "POST",
      secure: true,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<NotificationTestAcknowledgment>);

  /**
   * No description
   * * @tags Integration
   * @name GetNotificationEventsEndpoint
   * @request GET:/api/Integration/NotificationEvents
   * @secure
   */
  getNotificationEventsEndpoint = (params: RequestParams = {}) =>
    axiosObservable<NotificationEventOption[]>({
      url: `/api/Integration/NotificationEvents`,
      method: "GET",
      secure: true,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<NotificationEventOption[]>);

  /**
   * No description
   * * @tags Integration
   * @name ClearRadarrConfigurationEndpoint
   * @request DELETE:/api/Integration/Radarr/Configuration
   * @secure
   */
  clearRadarrConfigurationEndpoint = (params: RequestParams = {}) =>
    axiosObservable<BaseResultDTO>({
      url: `/api/Integration/Radarr/Configuration`,
      method: "DELETE",
      secure: true,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<BaseResultDTO>);

  /**
   * No description
   * * @tags Integration
   * @name CreateRadarrIntegrationEndpoint
   * @request POST:/api/Integration/Radarr/Configure
   * @secure
   */
  createRadarrIntegrationEndpoint = (
    data: CreateRadarrIntegrationRequest,
    params: RequestParams = {},
  ) =>
    axiosObservable<RadarrIntegrationDTO>({
      url: `/api/Integration/Radarr/Configure`,
      method: "POST",
      data: data,
      secure: true,
      type: ContentType.Json,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<RadarrIntegrationDTO>);

  /**
   * No description
   * * @tags Integration
   * @name TestConnectionToRadarrEndpoint
   * @request GET:/api/Integration/Radarr/TestConnection
   * @secure
   */
  testConnectionToRadarrEndpoint = (
    query?: {
      apiKey?: null | string;
      /** @format uuid */
      integrationId?: null | string;
      url?: null | string;
    },
    params: RequestParams = {},
  ) =>
    axiosObservable<TestConnectionToRadarrEndpointResponse>({
      url: `/api/Integration/Radarr/TestConnection`,
      method: "GET",
      params: query,
      secure: true,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<TestConnectionToRadarrEndpointResponse>);

  /**
   * No description
   * * @tags Integration
   * @name DeleteRadarrIntegrationEndpoint
   * @request DELETE:/api/Integration/Radarr/{integrationId}
   * @secure
   */
  deleteRadarrIntegrationEndpoint = (
    integrationId: string,
    query: {
      force: boolean;
    },
    params: RequestParams = {},
  ) =>
    axiosObservable<void>({
      url: `/api/Integration/Radarr/${integrationId}`,
      method: "DELETE",
      params: query,
      secure: true,
      ...params,
    }).pipe(apiCheckPipe<void>);

  /**
   * No description
   * * @tags Integration
   * @name GetRadarrIntegrationEndpoint
   * @request GET:/api/Integration/Radarr/{integrationId}
   * @secure
   */
  getRadarrIntegrationEndpoint = (
    integrationId: string,
    params: RequestParams = {},
  ) =>
    axiosObservable<RadarrIntegrationDTO>({
      url: `/api/Integration/Radarr/${integrationId}`,
      method: "GET",
      secure: true,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<RadarrIntegrationDTO>);

  /**
   * No description
   * * @tags Integration
   * @name UpdateRadarrIntegrationEndpoint
   * @request PUT:/api/Integration/Radarr/{integrationId}/Configure
   * @secure
   */
  updateRadarrIntegrationEndpoint = (
    integrationId: string,
    data: UpdateRadarrIntegrationRequest,
    params: RequestParams = {},
  ) =>
    axiosObservable<RadarrIntegrationDTO>({
      url: `/api/Integration/Radarr/${integrationId}/Configure`,
      method: "PUT",
      data: data,
      secure: true,
      type: ContentType.Json,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<RadarrIntegrationDTO>);

  /**
   * No description
   * * @tags Integration
   * @name SetupRadarrIntegrationEndpoint
   * @request POST:/api/Integration/Radarr/{integrationId}/Setup
   * @secure
   */
  setupRadarrIntegrationEndpoint = (
    integrationId: string,
    params: RequestParams = {},
  ) =>
    axiosObservable<RadarrIntegrationDTO>({
      url: `/api/Integration/Radarr/${integrationId}/Setup`,
      method: "POST",
      secure: true,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<RadarrIntegrationDTO>);

  /**
   * No description
   * * @tags Integration
   * @name ClearSonarrConfigurationEndpoint
   * @request DELETE:/api/Integration/Sonarr/Configuration
   * @secure
   */
  clearSonarrConfigurationEndpoint = (params: RequestParams = {}) =>
    axiosObservable<BaseResultDTO>({
      url: `/api/Integration/Sonarr/Configuration`,
      method: "DELETE",
      secure: true,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<BaseResultDTO>);

  /**
   * No description
   * * @tags Integration
   * @name CreateSonarrIntegrationEndpoint
   * @request POST:/api/Integration/Sonarr/Configure
   * @secure
   */
  createSonarrIntegrationEndpoint = (
    data: CreateSonarrIntegrationRequest,
    params: RequestParams = {},
  ) =>
    axiosObservable<SonarrIntegrationDTO>({
      url: `/api/Integration/Sonarr/Configure`,
      method: "POST",
      data: data,
      secure: true,
      type: ContentType.Json,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<SonarrIntegrationDTO>);

  /**
   * No description
   * * @tags Integration
   * @name TestConnectionToSonarrEndpoint
   * @request GET:/api/Integration/Sonarr/TestConnection
   * @secure
   */
  testConnectionToSonarrEndpoint = (
    query?: {
      apiKey?: null | string;
      /** @format uuid */
      integrationId?: null | string;
      url?: null | string;
    },
    params: RequestParams = {},
  ) =>
    axiosObservable<TestConnectionToSonarrEndpointResponse>({
      url: `/api/Integration/Sonarr/TestConnection`,
      method: "GET",
      params: query,
      secure: true,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<TestConnectionToSonarrEndpointResponse>);

  /**
   * No description
   * * @tags Integration
   * @name DeleteSonarrIntegrationEndpoint
   * @request DELETE:/api/Integration/Sonarr/{integrationId}
   * @secure
   */
  deleteSonarrIntegrationEndpoint = (
    integrationId: string,
    query: {
      force: boolean;
    },
    params: RequestParams = {},
  ) =>
    axiosObservable<void>({
      url: `/api/Integration/Sonarr/${integrationId}`,
      method: "DELETE",
      params: query,
      secure: true,
      ...params,
    }).pipe(apiCheckPipe<void>);

  /**
   * No description
   * * @tags Integration
   * @name GetSonarrIntegrationEndpoint
   * @request GET:/api/Integration/Sonarr/{integrationId}
   * @secure
   */
  getSonarrIntegrationEndpoint = (
    integrationId: string,
    params: RequestParams = {},
  ) =>
    axiosObservable<SonarrIntegrationDTO>({
      url: `/api/Integration/Sonarr/${integrationId}`,
      method: "GET",
      secure: true,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<SonarrIntegrationDTO>);

  /**
   * No description
   * * @tags Integration
   * @name UpdateSonarrIntegrationEndpoint
   * @request PUT:/api/Integration/Sonarr/{integrationId}/Configure
   * @secure
   */
  updateSonarrIntegrationEndpoint = (
    integrationId: string,
    data: UpdateSonarrIntegrationRequest,
    params: RequestParams = {},
  ) =>
    axiosObservable<SonarrIntegrationDTO>({
      url: `/api/Integration/Sonarr/${integrationId}/Configure`,
      method: "PUT",
      data: data,
      secure: true,
      type: ContentType.Json,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<SonarrIntegrationDTO>);

  /**
   * No description
   * * @tags Integration
   * @name SetupSonarrIntegrationEndpoint
   * @request POST:/api/Integration/Sonarr/{integrationId}/Setup
   * @secure
   */
  setupSonarrIntegrationEndpoint = (
    integrationId: string,
    params: RequestParams = {},
  ) =>
    axiosObservable<SonarrIntegrationDTO>({
      url: `/api/Integration/Sonarr/${integrationId}/Setup`,
      method: "POST",
      secure: true,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<SonarrIntegrationDTO>);

  /**
   * No description
   * * @tags Integration
   * @name CreateWebhookIntegrationEndpoint
   * @request POST:/api/Integration/Webhooks
   * @secure
   */
  createWebhookIntegrationEndpoint = (
    data: CreateWebhookIntegrationRequest,
    params: RequestParams = {},
  ) =>
    axiosObservable<WebhookIntegrationDTO>({
      url: `/api/Integration/Webhooks`,
      method: "POST",
      data: data,
      secure: true,
      type: ContentType.Json,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<WebhookIntegrationDTO>);

  /**
   * No description
   * * @tags Integration
   * @name CheckWebhookConnectionEndpoint
   * @request POST:/api/Integration/Webhooks/Connection
   * @secure
   */
  checkWebhookConnectionEndpoint = (
    data: CheckWebhookConnectionRequest,
    params: RequestParams = {},
  ) =>
    axiosObservable<NotificationTestAcknowledgment>({
      url: `/api/Integration/Webhooks/Connection`,
      method: "POST",
      data: data,
      secure: true,
      type: ContentType.Json,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<NotificationTestAcknowledgment>);

  /**
   * No description
   * * @tags Integration
   * @name DeleteWebhookIntegrationEndpoint
   * @request DELETE:/api/Integration/Webhooks/{integrationId}
   * @secure
   */
  deleteWebhookIntegrationEndpoint = (
    integrationId: string,
    params: RequestParams = {},
  ) =>
    axiosObservable<void>({
      url: `/api/Integration/Webhooks/${integrationId}`,
      method: "DELETE",
      secure: true,
      ...params,
    }).pipe(apiCheckPipe<void>);

  /**
   * No description
   * * @tags Integration
   * @name GetWebhookIntegrationEndpoint
   * @request GET:/api/Integration/Webhooks/{integrationId}
   * @secure
   */
  getWebhookIntegrationEndpoint = (
    integrationId: string,
    params: RequestParams = {},
  ) =>
    axiosObservable<WebhookIntegrationDTO>({
      url: `/api/Integration/Webhooks/${integrationId}`,
      method: "GET",
      secure: true,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<WebhookIntegrationDTO>);

  /**
   * No description
   * * @tags Integration
   * @name UpdateWebhookIntegrationEndpoint
   * @request PUT:/api/Integration/Webhooks/{integrationId}
   * @secure
   */
  updateWebhookIntegrationEndpoint = (
    integrationId: string,
    data: UpdateWebhookIntegrationRequest,
    params: RequestParams = {},
  ) =>
    axiosObservable<WebhookIntegrationDTO>({
      url: `/api/Integration/Webhooks/${integrationId}`,
      method: "PUT",
      data: data,
      secure: true,
      type: ContentType.Json,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<WebhookIntegrationDTO>);

  /**
   * No description
   * * @tags Integration
   * @name TestWebhookIntegrationEndpoint
   * @request POST:/api/Integration/Webhooks/{integrationId}/Test
   * @secure
   */
  testWebhookIntegrationEndpoint = (
    integrationId: string,
    params: RequestParams = {},
  ) =>
    axiosObservable<NotificationTestAcknowledgment>({
      url: `/api/Integration/Webhooks/${integrationId}/Test`,
      method: "POST",
      secure: true,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<NotificationTestAcknowledgment>);
}

export class IntegrationPaths {
  static getIntegrationsEndpoint = () =>
    queryString.stringifyUrl({ url: `/api/Integration` });

  static createAppriseIntegrationEndpoint = () =>
    queryString.stringifyUrl({ url: `/api/Integration/Apprise` });

  static checkAppriseConnectionEndpoint = () =>
    queryString.stringifyUrl({ url: `/api/Integration/Apprise/Connection` });

  static deleteAppriseIntegrationEndpoint = (integrationId: string) =>
    queryString.stringifyUrl({
      url: `/api/Integration/Apprise/${integrationId}`,
    });

  static getAppriseIntegrationEndpoint = (integrationId: string) =>
    queryString.stringifyUrl({
      url: `/api/Integration/Apprise/${integrationId}`,
    });

  static updateAppriseIntegrationEndpoint = (integrationId: string) =>
    queryString.stringifyUrl({
      url: `/api/Integration/Apprise/${integrationId}`,
    });

  static testAppriseIntegrationEndpoint = (integrationId: string) =>
    queryString.stringifyUrl({
      url: `/api/Integration/Apprise/${integrationId}/Test`,
    });

  static getNotificationEventsEndpoint = () =>
    queryString.stringifyUrl({ url: `/api/Integration/NotificationEvents` });

  static clearRadarrConfigurationEndpoint = () =>
    queryString.stringifyUrl({ url: `/api/Integration/Radarr/Configuration` });

  static createRadarrIntegrationEndpoint = () =>
    queryString.stringifyUrl({ url: `/api/Integration/Radarr/Configure` });

  static testConnectionToRadarrEndpoint = (query?: {
    apiKey?: null | string;
    /** @format uuid */
    integrationId?: null | string;
    url?: null | string;
  }) =>
    queryString.stringifyUrl({
      url: `/api/Integration/Radarr/TestConnection`,
      query,
    });

  static deleteRadarrIntegrationEndpoint = (
    integrationId: string,
    query: {
      force: boolean;
    },
  ) =>
    queryString.stringifyUrl({
      url: `/api/Integration/Radarr/${integrationId}`,
      query,
    });

  static getRadarrIntegrationEndpoint = (integrationId: string) =>
    queryString.stringifyUrl({
      url: `/api/Integration/Radarr/${integrationId}`,
    });

  static updateRadarrIntegrationEndpoint = (integrationId: string) =>
    queryString.stringifyUrl({
      url: `/api/Integration/Radarr/${integrationId}/Configure`,
    });

  static setupRadarrIntegrationEndpoint = (integrationId: string) =>
    queryString.stringifyUrl({
      url: `/api/Integration/Radarr/${integrationId}/Setup`,
    });

  static clearSonarrConfigurationEndpoint = () =>
    queryString.stringifyUrl({ url: `/api/Integration/Sonarr/Configuration` });

  static createSonarrIntegrationEndpoint = () =>
    queryString.stringifyUrl({ url: `/api/Integration/Sonarr/Configure` });

  static testConnectionToSonarrEndpoint = (query?: {
    apiKey?: null | string;
    /** @format uuid */
    integrationId?: null | string;
    url?: null | string;
  }) =>
    queryString.stringifyUrl({
      url: `/api/Integration/Sonarr/TestConnection`,
      query,
    });

  static deleteSonarrIntegrationEndpoint = (
    integrationId: string,
    query: {
      force: boolean;
    },
  ) =>
    queryString.stringifyUrl({
      url: `/api/Integration/Sonarr/${integrationId}`,
      query,
    });

  static getSonarrIntegrationEndpoint = (integrationId: string) =>
    queryString.stringifyUrl({
      url: `/api/Integration/Sonarr/${integrationId}`,
    });

  static updateSonarrIntegrationEndpoint = (integrationId: string) =>
    queryString.stringifyUrl({
      url: `/api/Integration/Sonarr/${integrationId}/Configure`,
    });

  static setupSonarrIntegrationEndpoint = (integrationId: string) =>
    queryString.stringifyUrl({
      url: `/api/Integration/Sonarr/${integrationId}/Setup`,
    });

  static createWebhookIntegrationEndpoint = () =>
    queryString.stringifyUrl({ url: `/api/Integration/Webhooks` });

  static checkWebhookConnectionEndpoint = () =>
    queryString.stringifyUrl({ url: `/api/Integration/Webhooks/Connection` });

  static deleteWebhookIntegrationEndpoint = (integrationId: string) =>
    queryString.stringifyUrl({
      url: `/api/Integration/Webhooks/${integrationId}`,
    });

  static getWebhookIntegrationEndpoint = (integrationId: string) =>
    queryString.stringifyUrl({
      url: `/api/Integration/Webhooks/${integrationId}`,
    });

  static updateWebhookIntegrationEndpoint = (integrationId: string) =>
    queryString.stringifyUrl({
      url: `/api/Integration/Webhooks/${integrationId}`,
    });

  static testWebhookIntegrationEndpoint = (integrationId: string) =>
    queryString.stringifyUrl({
      url: `/api/Integration/Webhooks/${integrationId}/Test`,
    });
}
