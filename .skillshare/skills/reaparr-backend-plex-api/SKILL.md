---
name: reaparr-backend-plex-api
description: Mandatory after reaparr-backend for any direct Plex.tv or Plex Media Server API work in Reaparr, including planning, implementing, migrating, testing, debugging, or reviewing SDK calls and their wire contracts.
---

# Direct Plex API calls in Reaparr

Load `reaparr-backend` first. Use this skill whenever the task depends on what Reaparr sends to Plex or receives from it, even if the change is in a caller or test outside `src/PlexApi`. Reading stored Plex metadata or calling Reaparr’s own HTTP API is not by itself direct Plex API work.

## What this integration is based on

- **Wire contract:** the [OpenPlexApi specification](https://github.com/OpenPlexApi/OpenPlexApi.Specification) describes the Plex.tv and Plex Media Server (PMS) operations. Identify the host first: `CreateTvClient(...)` targets `https://plex.tv/api/v2`, not a user's server. For PMS, preserve the selected server connection and its token; never send server requests through the cloud factory.
- **Callable C# API:** `src/PlexApi/PlexApi.csproj` pins the `OpenPlexApi` NuGet package; `src/PlexApi/packages.lock.json` records the resolved dependencies. That package is generated from the spec by [OpenPlexApi.CSharp.SDK](https://github.com/OpenPlexApi/OpenPlexApi.CSharp.SDK) using OpenAPI Generator `7.28.0` (`csharp`, `generichost`) with custom templates exposing a single disposable `IPlexClient` / `PlexClient` facade and generic `IApiResponse<T>` / `IApiResponse` responses. Always check the pinned SDK version and its generated `OpenPlexApi.Api`, `OpenPlexApi.Client`, and `OpenPlexApi.Model` types rather than guessing from upstream `master`.
- **Reaparr contract:** the existing command, its consumers, and their behavior tests determine what must survive any change.

## Change the outbound call, not its callers

1. Identify the existing handler and which callers depend on its success payload, Plex errors, status codes, or cancellation. Change that outbound operation in place. For a new operation, follow the nearest operation folder and `reaparr-command-handler-patterns`: expose a Reaparr `ICommand<Result<T>>` and Reaparr DTO/result type in `src/PlexApi.Contracts` when consumed across projects; implement it in `src/PlexApi`. An SDK method does not, by itself, need a new Reaparr HTTP route.
2. Create the client via `IPlexApiClientFactory` (`using var client = ...`) and **call the generated SDK operation directly inside the handler**:
   - **Plex.tv (`https://plex.tv/api/v2`):** `using var client = _plexApiClientFactory.CreateTvClient(authToken, clientId, options);`
   - **PMS by server ID (resolves server token, account `ClientId`, and chosen connection URL):** `var clientResult = await _plexApiClientFactory.CreateClientAsync(plexServerId, ...); using var client = clientResult.Value;`
   - **PMS with explicit options (e.g., probes, custom URL, or explicit `ClientId`):** `using var client = _plexApiClientFactory.CreateClient(authToken, options);` or `CreateClient(options);` (omits `X-Plex-Client-Identifier` when `options.ClientId` is null/empty; never invent a hardcoded default client ID).
   - `X-Plex-Token` and `X-Plex-Client-Identifier` are bound on `PlexClient` instantiation, not passed to individual API methods. Never put credentials on shared static `HttpClient` defaults or reuse one `PlexClient` across different destinations/accounts.
   - Keep generated `OpenPlexApi.Model` types inside `src/PlexApi`; do not expose them in `src/PlexApi.Contracts` or add a wrapper service/interface per endpoint.
3. Pipe every SDK call directly into parameterless `.ToResponse()` from `src/PlexApi/_Shared/Extensions/PlexApiResponseExtensions.cs`:
   - `Task<IApiResponse<T>>.ToResponse()` → `Task<Result<T>>` (deserializes `T` on any 2xx; **no mapper lambda** and **no `CancellationToken` parameter**).
   - `Task<IApiResponse>.ToResponse()` → `Task<Result>` for bodyless operations.
   - Pass `cancellationToken: ct` to the SDK method itself. `ToResponse()` handles exception translation, caller cancellation vs timeout (`408` with `IsCancelled == false`), empty/HTML/`Bad Gateway`/`HttpRequestException` (`502`), `JsonException` (unmapped failed `Result` logged as error), `401` (`AddPlex401UnauthorizedError()` + parsed `PlexError`s), other non-2xx status codes, and logging.
   - Note that `AddPlex401UnauthorizedError()` records status code `601` (not HTTP `401`) so callers can distinguish Plex auth rejection from Reaparr's own web API `401`. Handlers that surface raw HTTP status (such as `GetServerStatusCommandHandler`) explicitly map `responseResult.HasPlex401UnauthorizedError()` to `401`.
4. Map the returned model to the existing command result in the handler. Preserve existing input validators and caller sources of truth. Don't capture or invent upstream status metadata a caller doesn't need.

### Call-site syntax: Plex.tv sign-in

Keep the request data next to the generated call so the reader can see exactly what goes over the wire (`src/PlexApi/PlexAccount/PlexSignIn/PlexSignInCommandHandler.cs`):

```csharp
using var client = _plexApiClientFactory.CreateTvClient(clientId: command.ClientId);
var response = await client
    .PlexTvV2Authentication.PostUsersSignInDataAsync(
        login: command.Username,
        password: command.Password,
        rememberMe: false,
        verificationCode: command.VerificationCode,
        cancellationToken: ct
    )
    .ToResponse();
if (response.IsCancelledOrFailed)
    return response.ToResult<PlexSignInCommandResult>().LogIfFailed();
```

On success, map in the same handler with `response.Map(account => new PlexSignInCommandResult { ... })`.

### Call-site syntax: PMS server call

For PMS operations backed by a stored server (`CreateClientAsync` resolves token, account `ClientId`, and connection URL):

```csharp
var clientResult = await _plexApiClientFactory.CreateClientAsync(
    plexLibrary.PlexServerId,
    timeout: 30,
    retryCount: 3,
    cancellationToken: ct
);
if (clientResult.IsCancelledOrFailed)
    return clientResult.ToResult().LogIfFailed();

using var client = clientResult.Value;
var response = await client
    .Content.ListContentAsync(
        libraryKey,
        xPlexContainerStart: 0,
        xPlexContainerSize: 0,
        type: (MediaType)mediaType.ToPlexMetadataTypeId(),
        sort: "titleSort:asc",
        cancellationToken: ct
    )
    .ToResponse();
```

## Transport, retries, and request options

- `PlexApiClientFactory` obtains a single default `HttpClient` from `IHttpClientFactory` backed by `DefaultHttpClientRetryHandler` (Polly v8).
- Per-client `Timeout`, `RetryCount` (including `0`, handled natively by Polly with an empty pass-through pipeline), `RetryProgressAction`, and sanitized `AdditionalQuery` (applied with Flurl) flow through `PlexApiClientOptions` and `PlexClient`'s `configureRequest` callback into `HttpRequestMessage.Options` (`SetRetryCount` / `SetRetryProgressCallback`).
- Never write custom retry loops in handlers, stack extra `HttpClient` wrappers, or introduce `AsyncLocal` callback scopes. If the default transport causes a concrete consumer-visible problem, show the failing behavior and get explicit agreement before adding transport infrastructure.

## Reference handlers

- `src/PlexApi/PlexAccount/PlexSignIn/PlexSignInCommandHandler.cs`: `PlexTvV2Authentication.PostUsersSignInDataAsync` sends credentials and `clientId` without a token; verification challenges (`PlexError` code `1029`) remain distinguishable from bad passwords.
- `src/PlexApi/PlexAccount/ValidatePlexTvToken/ValidatePlexTvTokenCommandHandler.cs`: short-circuits on `ct.IsCancellationRequested` before creating a client; `PlexTvV2Authentication.GetTokenDetailsAsync` sends token + `clientId`; an upstream `401` means rejected token whereas timeout/cancellation does not revoke access.
- `src/PlexApi/PlexAccount/GetAccessiblePlexServers/GetAccessiblePlexServersCommandHandler.cs`: `PlexTvV2Plex.GetServerResourcesAsync` with account token and `ClientId`.
- `src/PlexApi/PlexServer/GetServerStatus/GetServerStatusCommandHandler.cs`: accountless PMS probe via `CreateClient(options)` + `General.GetIdentityAsync(ct).ToResponse()`.

## Maintaining an operation and upstream fixes

- All outbound Plex API handlers in `src/PlexApi` use `OpenPlexApi`. Never add new `LukeHagar.PlexAPI.SDK` (Speakeasy) calls (it remains only in `PlexApi.Contracts` / `tests/BaseTests` fake-data builders and a few legacy mapper overloads until tests are migrated).
- If a signature, enum name, or payload looks wrong, compare the real Plex wire traffic (secrets removed), the matching revision of `OpenPlexApi.Specification`, and the generated code in `OpenPlexApi.CSharp.SDK`:
  - Wrong path, content type, parameter, `required` list, or enum naming (`x-enum-varnames` with double-quoted `PascalCase` names, keeping `enum` wire values unchanged) belongs in `OpenPlexApi.Specification`.
  - Generator template or mapping issues belong in `OpenPlexApi.CSharp.SDK` (`templates/libraries/generichost/` and `scripts/generate.sh`), released via `.github/workflows/regenerate.yml` and consumed as a pinned `OpenPlexApi` NuGet package.
  - Never patch generated C# or vendor a local SDK copy inside Reaparr.
- On an `OpenPlexApi` NuGet upgrade, update the version pin in `src/PlexApi/PlexApi.csproj` and solution `packages.lock.json` files together, align any renamed enum members/models, and run `Reaparr.PlexApi.UnitTests` and affected caller tests. Update this skill if the maintained pattern changes.

## Verify at the wire and the caller

Exercise the real generated `OpenPlexApi` request over `PlexApiHttpClientFixture` with a mocked HTTP response. Assert the HTTP method, path, query parameters, required headers (`X-Plex-Token`, `X-Plex-Client-Identifier`), body, and the mapped result, `PlexError`, timeout, or cancellation behavior that callers rely on. Use synthetic credentials. Do not test internal mock plumbing that doesn't reflect wire or caller behavior. Start with `tests/UnitTests/PlexApi.UnitTests/` for existing handler and factory patterns.
