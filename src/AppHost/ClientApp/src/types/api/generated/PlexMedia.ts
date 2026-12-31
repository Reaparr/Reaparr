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
  GetMediaFileInfoBatchEndpointRequest,
  PlexMediaComparisonDetailsDTO,
  PlexMediaComparisonState,
  PlexMediaDTO,
  PlexMediaEnrichmentDTO,
  PlexMediaFileInfoBatchItemDTO,
  PlexMediaFileInfoDTO,
  PlexMediaStatisticsDTO,
  PlexMediaType,
} from "./data-contracts";

import { apiCheckPipe, axiosObservable } from "@api/base";
import queryString from "query-string";

export class PlexMedia {
  /**
   * No description
   * * @tags Plexmedia
   * @name GetAllMediaByTypeEndpoint
   * @request GET:/api/PlexMedia
   * @secure
   */
  getAllMediaByTypeEndpoint = (
    query: {
      audioLanguage?: null | string;
      comparisonState?: PlexMediaComparisonState;
      /** @format int32 */
      countryId?: null | number;
      /** @default false */
      filterOfflineMedia: boolean;
      /** @default false */
      filterOwnedMedia: boolean;
      /** @format int32 */
      genreId?: null | number;
      lyricsLanguage?: null | string;
      mediaType: PlexMediaType;
      /** @format int32 */
      page?: null | number;
      /** @format int32 */
      plexLibraryId?: null | number;
      q?: null | string;
      /** @format int32 */
      qualityId?: null | number;
      /** @format int32 */
      roleId?: null | number;
      /** @format int32 */
      size?: null | number;
      sort?: null | string;
      subtitleLanguage?: null | string;
    },
    params: RequestParams = {},
  ) =>
    axiosObservable<PlexMediaStatisticsDTO>({
      url: `/api/PlexMedia`,
      method: "GET",
      params: query,
      secure: true,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<PlexMediaStatisticsDTO>);

  /**
   * No description
   * * @tags Plexmedia
   * @name GetMediaComparisonDetailsEndpoint
   * @request GET:/api/PlexMedia/comparison-details/{plexMediaId}
   * @secure
   */
  getMediaComparisonDetailsEndpoint = (
    plexMediaId: number,
    query: {
      type: PlexMediaType;
    },
    params: RequestParams = {},
  ) =>
    axiosObservable<PlexMediaComparisonDetailsDTO>({
      url: `/api/PlexMedia/comparison-details/${plexMediaId}`,
      method: "GET",
      params: query,
      secure: true,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<PlexMediaComparisonDetailsDTO>);

  /**
   * No description
   * * @tags Plexmedia
   * @name GetMediaDetailByIdEndpoint
   * @request GET:/api/PlexMedia/detail/{plexMediaId}
   * @secure
   */
  getMediaDetailByIdEndpoint = (
    plexMediaId: number,
    query: {
      type: PlexMediaType;
    },
    params: RequestParams = {},
  ) =>
    axiosObservable<PlexMediaDTO>({
      url: `/api/PlexMedia/detail/${plexMediaId}`,
      method: "GET",
      params: query,
      secure: true,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<PlexMediaDTO>);

  /**
   * No description
   * * @tags Plexmedia
   * @name GetMediaEnrichmentEndpoint
   * @request GET:/api/PlexMedia/enrichment/{plexMediaId}
   * @secure
   */
  getMediaEnrichmentEndpoint = (
    plexMediaId: number,
    query: {
      type: PlexMediaType;
    },
    params: RequestParams = {},
  ) =>
    axiosObservable<PlexMediaEnrichmentDTO>({
      url: `/api/PlexMedia/enrichment/${plexMediaId}`,
      method: "GET",
      params: query,
      secure: true,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<PlexMediaEnrichmentDTO>);

  /**
   * No description
   * * @tags Plexmedia
   * @name GetMediaFileInfoBatchEndpoint
   * @request POST:/api/PlexMedia/file-info/batch
   * @secure
   */
  getMediaFileInfoBatchEndpoint = (
    data: GetMediaFileInfoBatchEndpointRequest,
    params: RequestParams = {},
  ) =>
    axiosObservable<PlexMediaFileInfoBatchItemDTO[]>({
      url: `/api/PlexMedia/file-info/batch`,
      method: "POST",
      data: data,
      secure: true,
      type: ContentType.Json,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<PlexMediaFileInfoBatchItemDTO[]>);

  /**
   * No description
   * * @tags Plexmedia
   * @name GetMediaFileInfoEndpoint
   * @request GET:/api/PlexMedia/file-info/{plexMediaId}
   * @secure
   */
  getMediaFileInfoEndpoint = (
    plexMediaId: number,
    query: {
      type: PlexMediaType;
    },
    params: RequestParams = {},
  ) =>
    axiosObservable<PlexMediaFileInfoDTO[]>({
      url: `/api/PlexMedia/file-info/${plexMediaId}`,
      method: "GET",
      params: query,
      secure: true,
      responseType: "json",
      ...params,
    }).pipe(apiCheckPipe<PlexMediaFileInfoDTO[]>);

  /**
   * @description Proxies image bytes from Plex servers with CORS headers.
   * * @tags Plexmedia
   * @name GetPlexMediaThumbnailImageEndpoint
   * @summary Proxy Plex image
   * @request GET:/api/PlexMedia/thumbnail
   * @secure
   */
  getPlexMediaThumbnailImageEndpoint = (
    query: {
      /**
       * @format int32
       * @min 1
       * @max 4096
       * @example 400
       */
      height: number;
      /**
       * @format int32
       * @exclusiveMin 0
       * @example 57920
       */
      metaDataKey: number;
      /**
       * @format int32
       * @exclusiveMin 0
       * @example 1756014789
       */
      plexKey: number;
      /**
       * @format int32
       * @exclusiveMin 0
       * @example 1
       */
      plexServerId: number;
      /**
       * @format int32
       * @min 1
       * @max 4096
       * @example 200
       */
      width: number;
    },
    params: RequestParams = {},
  ) =>
    axiosObservable<Blob>({
      url: `/api/PlexMedia/thumbnail`,
      method: "GET",
      params: query,
      secure: true,
      responseType: "blob",
      ...params,
    }).pipe(apiCheckPipe<Blob>);
}

export class PlexMediaPaths {
  static getAllMediaByTypeEndpoint = (query: {
    audioLanguage?: null | string;
    comparisonState?: PlexMediaComparisonState;
    /** @format int32 */
    countryId?: null | number;
    /** @default false */
    filterOfflineMedia: boolean;
    /** @default false */
    filterOwnedMedia: boolean;
    /** @format int32 */
    genreId?: null | number;
    lyricsLanguage?: null | string;
    mediaType: PlexMediaType;
    /** @format int32 */
    page?: null | number;
    /** @format int32 */
    plexLibraryId?: null | number;
    q?: null | string;
    /** @format int32 */
    qualityId?: null | number;
    /** @format int32 */
    roleId?: null | number;
    /** @format int32 */
    size?: null | number;
    sort?: null | string;
    subtitleLanguage?: null | string;
  }) => queryString.stringifyUrl({ url: `/api/PlexMedia`, query });

  static getMediaComparisonDetailsEndpoint = (
    plexMediaId: number,
    query: {
      type: PlexMediaType;
    },
  ) =>
    queryString.stringifyUrl({
      url: `/api/PlexMedia/comparison-details/${plexMediaId}`,
      query,
    });

  static getMediaDetailByIdEndpoint = (
    plexMediaId: number,
    query: {
      type: PlexMediaType;
    },
  ) =>
    queryString.stringifyUrl({
      url: `/api/PlexMedia/detail/${plexMediaId}`,
      query,
    });

  static getMediaEnrichmentEndpoint = (
    plexMediaId: number,
    query: {
      type: PlexMediaType;
    },
  ) =>
    queryString.stringifyUrl({
      url: `/api/PlexMedia/enrichment/${plexMediaId}`,
      query,
    });

  static getMediaFileInfoBatchEndpoint = () =>
    queryString.stringifyUrl({ url: `/api/PlexMedia/file-info/batch` });

  static getMediaFileInfoEndpoint = (
    plexMediaId: number,
    query: {
      type: PlexMediaType;
    },
  ) =>
    queryString.stringifyUrl({
      url: `/api/PlexMedia/file-info/${plexMediaId}`,
      query,
    });

  static getPlexMediaThumbnailImageEndpoint = (query: {
    /**
     * @format int32
     * @min 1
     * @max 4096
     * @example 400
     */
    height: number;
    /**
     * @format int32
     * @exclusiveMin 0
     * @example 57920
     */
    metaDataKey: number;
    /**
     * @format int32
     * @exclusiveMin 0
     * @example 1756014789
     */
    plexKey: number;
    /**
     * @format int32
     * @exclusiveMin 0
     * @example 1
     */
    plexServerId: number;
    /**
     * @format int32
     * @min 1
     * @max 4096
     * @example 200
     */
    width: number;
  }) => queryString.stringifyUrl({ url: `/api/PlexMedia/thumbnail`, query });
}
