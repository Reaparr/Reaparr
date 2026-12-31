---
name: reaparr-backend-plex-api
description: Mandatory after reaparr-backend for any direct Plex.tv or Plex Media Server API work in Reaparr, including planning, implementing, migrating, testing, debugging, or reviewing SDK calls and their wire contracts.
---

# Direct Plex API calls in Reaparr

Load `reaparr-backend` first. Use this skill whenever the task depends on what Reaparr sends to Plex or receives from it, even if the change is in a caller or test outside `src/PlexApi`. Reading stored Plex metadata or calling Reaparr’s own HTTP API is not by itself direct Plex API work.

## What this integration is based on

- **Wire contract:** the [OpenPlexApi specification](https://github.com/OpenPlexApi/OpenPlexApi.Specification) describes the Plex.tv and Plex Media Server (PMS) operations. Identify the host first: `CreateTvClient(...)` targets `https://plex.tv/api/v2`, not a user's server. For PMS, preserve the selected server connection and its token; never send server requests through the cloud factory.
- **Callable C# API:** `src/PlexApi/PlexApi.csproj` pins the `OpenPlexApi` package; `src/PlexApi/packages.lock.json` records resolved dependencies. Check that version's generated API, client and models, not the default branch of [OpenPlexApi.CSharp.SDK](https://github.com/OpenPlexApi/OpenPlexApi.CSharp.SDK).
- **Reaparr contract:** the existing command, its consumers, and their behavior tests determine what must survive any change.

## Change the outbound call, not its callers

1. Identify the existing handler and which callers depend on its success payload, Plex errors, status codes, or cancellation. Change that outbound operation in place. For a new operation, follow the nearest operation folder and `reaparr-command-handler-patterns`: expose a Reaparr `ICommand<Result<T>>` and Reaparr DTO/result type in `src/PlexApi.Contracts` when consumed across projects; implement it in `src/PlexApi`. An SDK method does not, by itself, need a new Reaparr HTTP route.
2. Create the client via `IPlexApiClientFactory` (`using var client = ...`) and **call the generated SDK operation directly inside the handler**:
   - **Plex.tv (`https://plex.tv/api/v2`):** `using var client = _plexApiClientFactory.CreateTvClient(authToken, clientId, options);`
   - **PMS by server ID:** use `CreateClientAsync` to resolve the server token, account `ClientId` and chosen connection. Guard the result before accessing `.Value` as in the PMS example below.
   - **Library sync:** pass the local `SyncLibraryId` for section lookup and every new sync client, including photo navigation. Resolve the token and client identifier together from eligible library grants; never fall back to a server-only token. Explicit account discovery must still work before any grants exist.
   - **Downloads:** use the file’s server and local library for links, direct probes and retries, stream metadata and both decisions. Recheck the decision account’s grant for the DASH manifest; never substitute another account within its session. Keep server-wide metadata batches unscoped.
   - **PMS with explicit options (e.g., probes, custom URL, or explicit `ClientId`):** `using var client = _plexApiClientFactory.CreateClient(authToken, options);` or `CreateClient(options);` (omits `X-Plex-Client-Identifier` when `options.ClientId` is null/empty; never invent a hardcoded default client ID).
   - `X-Plex-Token` and `X-Plex-Client-Identifier` are bound on `PlexClient` instantiation, not passed to individual API methods. Never put credentials on shared static `HttpClient` defaults or reuse one `PlexClient` across different destinations/accounts.
   - Keep generated `OpenPlexApi.Model` types inside `src/PlexApi`; do not expose them in `src/PlexApi.Contracts` or add a wrapper service/interface per endpoint.
3. Pipe every SDK call directly into parameterless `.ToResponse()` from `src/PlexApi/_Shared/Extensions/PlexApiResponseExtensions.cs`:
   - `Task<IApiResponse<T>>.ToResponse()` → `Task<Result<T>>` (deserializes `T` on any 2xx; **no mapper lambda** and **no `CancellationToken` parameter**).
   - `Task<IApiResponse>.ToResponse()` → `Task<Result>` for bodyless operations.
   - Pass `cancellationToken: ct` to the SDK method itself. `ToResponse()` handles exception translation, caller cancellation vs timeout (`408` with `IsCancelled == false`), empty/HTML/`Bad Gateway`/`HttpRequestException` (`502`), `JsonException` (unmapped failed `Result` logged as error), `401` (`AddPlex401UnauthorizedError()` + parsed `PlexError`s), other non-2xx status codes, and logging.
   - Note that `AddPlex401UnauthorizedError()` records status code `601` (not HTTP `401`) so callers can distinguish Plex auth rejection from Reaparr's own web API `401`. Handlers that surface raw HTTP status (such as `GetServerStatusCommandHandler`) explicitly map `responseResult.HasPlex401UnauthorizedError()` to `401`.
4. Have the handler call a dedicated mapper in `src/PlexApi` to convert the SDK model to the command result (see `reaparr-backend` → **Enums and mapping**). Preserve existing input validators and caller sources of truth. Don't capture or invent upstream status metadata a caller doesn't need.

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

### PMS server call

See `src/PlexApi/PlexLibrary/GetLibraryMedia/GetLibraryMediaTotalsCommand.cs` for `CreateClientAsync`, guarded disposal and `ListContentAsync`. The zero-size request is for progress totals only. Missing estimates are recoverable there; do not copy that recovery into inventory retrieval.

## Transport, retries, and request options

- `PlexApiClientFactory` obtains a single default `HttpClient` from `IHttpClientFactory` backed by `DefaultHttpClientRetryHandler` (Polly v8).
- `PlexApiClientFactory.CreateClientCore` disables the client-wide timeout and sets a **per-attempt** timeout and JSON buffering on the request. A retry count of zero means one attempt, not an unlimited timeout. Keep `RetryProgressAction` distinct from `OnTimeoutRetry`. `AdditionalQuery` overrides allowed URL keys after protected keys are excluded; it is not a retry option.
- Check the factory's registered converters before diagnosing an SDK defect. Credits-marker preferences, decision payload numbers and server resources have targeted handling. Use the real factory in tests so these conversions and request options run; see `tests/UnitTests/PlexApi.UnitTests/PlexApiClient/PlexApiClientFactory.Execution.UnitTests.cs`.
- `DefaultHttpClientRetryHandler` limits Plex retries to GET/HEAD and budgets the entire operation. A 429 delay must leave room for another full attempt; returning the response can be intentional. Preserve this in `tests/UnitTests/Application.UnitTests/Config/HttpClient/DefaultHttpClientRetryHandler.UnitTests.cs`. Do not stack retry loops, HTTP wrappers or callback scopes in handlers.
- Before proposing backoff, trace one failing request through transport retries and the library pager. Retrying the same request and retrying a smaller page solve different problems. Check what the current branch already does, count actual HTTP attempts, and verify that recovery resumes at the same offset without skipping or duplicating records. A recovered attempt is not a failed sync.

## Reference handlers

- `src/PlexApi/PlexAccount/PlexSignIn/PlexSignInCommandHandler.cs`: `PlexTvV2Authentication.PostUsersSignInDataAsync` sends credentials and `clientId` without a token; verification challenges (`PlexError` code `1029`) remain distinguishable from bad passwords.
- `src/PlexApi/PlexAccount/ValidatePlexTvToken/ValidatePlexTvTokenCommandHandler.cs`: short-circuits on `ct.IsCancellationRequested` before creating a client; `PlexTvV2Authentication.GetTokenDetailsAsync` sends token + `clientId`; an upstream `401` means rejected token whereas timeout/cancellation does not revoke access.
- `src/PlexApi/PlexAccount/GetAccessiblePlexServers/GetAccessiblePlexServersCommandHandler.cs`: `PlexTvV2Plex.GetServerResourcesAsync` with account token and `ClientId`.
- `src/PlexApi/PlexServer/GetServerStatus/GetServerStatusCommandHandler.cs`: accountless PMS probe via `CreateClient(options)` + `General.GetIdentityAsync(ct).ToResponse()`.

## Maintaining an operation and upstream fixes

- For a deserialization failure, identify the operation, JSON path, offending wire value/type and expected model type from a minimal sanitized excerpt. Compare the pinned SDK and factory converters first. Use the existing `ToResponse()` diagnostic rather than adding payload logging or catches to individual handlers. Check sibling response models. Verify the caller preserves inventory on failed decoding, distinct from a valid empty response (backend **Plex API authority**).
- For sync, distinguish **progress estimates** from **inventory integrity**. A missing or stale preflight count alone must not reject usable media. Filter isolated invalid or duplicate records where the operation allows it. Preserve the operation's paging guarantees: a stalled page or failed retrieval is not proof of an empty library. Test valid empty, usable records with a bad estimate, and incomplete retrieval separately when changing this logic.
- Keep expected transport failures at the shared response boundary. Check typed and bodyless operations together: caller cancellation, timeout and connection refusal must remain distinguishable without turning routine failures into unexpected exception reports. Do not discard unexpected causes to reduce noise.

- All outbound Plex API handlers in `src/PlexApi` use `OpenPlexApi`. Never add new `LukeHagar.PlexAPI.SDK` (Speakeasy) calls (it remains only in `PlexApi.Contracts` / `tests/BaseTests` fake-data builders and a few legacy mapper overloads until tests are migrated).
- If a signature, enum name, or payload looks wrong, compare the real Plex wire traffic (secrets removed), the matching revision of `OpenPlexApi.Specification`, and the generated code in `OpenPlexApi.CSharp.SDK`:
  - Wrong path, content type, parameter, `required` list, or enum naming (`x-enum-varnames` with double-quoted `PascalCase` names, keeping `enum` wire values unchanged) belongs in `OpenPlexApi.Specification`.
  - Generator template or mapping issues belong in the upstream `OpenPlexApi.CSharp.SDK` repository. Inspect its generation configuration and release workflow at the matching revision, then consume the released package through Reaparr's pin.
  - Never patch generated C# or vendor a local SDK copy inside Reaparr.
- On an `OpenPlexApi` NuGet upgrade, update the version pin in `src/PlexApi/PlexApi.csproj` and solution `packages.lock.json` files together and align any renamed enum members/models. Update this skill if the maintained pattern changes. For requested validation select the affected Plex API and caller tests through `reaparr-backend`.

## Verify at the wire and the caller

Exercise the real generated `OpenPlexApi` request over `PlexApiHttpClientFixture` with a mocked HTTP response. Assert the HTTP method, path, query parameters, required headers (`X-Plex-Token`, `X-Plex-Client-Identifier`), body, and the mapped result, `PlexError`, timeout, or cancellation behavior that callers rely on. Use synthetic credentials. Do not test internal mock plumbing that doesn't reflect wire or caller behavior. Start with `tests/UnitTests/PlexApi.UnitTests/` for existing handler and factory patterns.
