# Plex SDK integration plan — not authorized for production yet

Decision: **PARTIAL GO**, beginning with DTOs or a single read operation. No production project needs to reference the experiment.

1. **Stabilize the input.** Pin a public community commit; keep official PMS as a cross-check. Confirm licensing for generated redistribution. Review only the selected operations and their reachable schemas; upstream remaining operations are not implied supported. Record a compatible Plex version/fixture matrix.
2. **Keep the existing seam.** Generate an internal project. Keep `IPlexApiClientFactory` (or the existing command boundary where the factory currently exposes vendor types), request budgets, token acquisition, Reaparr Results, and domain mapping owned by Reaparr. Do not expose generated DTOs from domain entities or introduce a public package. If lifting just models is cheaper, keep the native request and deserialize the generated DTO into the same domain mapping. Use separate accounts/cloud and PMS registrations; bind the already-validated URI and token once per client and let the named `IHttpClientFactory` handler pool be shared. Do not register per-account token containers as application singletons.
3. **Pilot discovery or identity, one route at a time.** Run captures against both implementations and compare HTTP method, route, projected response and status/cancellation classification. Observe with sanitized operation identifiers and status codes only; never log raw response, token, password, query URL, or credential-bearing exception. Disable automatic redirects, forwarding only after deliberate origin revalidation. Leave the existing reader as rollback until parity is demonstrated; remove it after approved cutover.
4. **Gate sections and batch metadata separately.** Verify the exact `/library/sections/all` route and paging location, folder and children raw query passthrough, true list/count parity, incremental cutoff semantics, successful empty versus failed/incomplete, duplicates and nulls, rating keys and long files, photo/music variants and unknown fields/enums. Run against sanitized PMS captures across supported versions. Compare equal projected fields and types before accepting allocation benchmarks. Never use a failed or partial snapshot for reconciliation.
5. **Retain handwritten transfer and orchestration.** Keep validated Part.Key and manifest-derived URL resolution, `Range`, resume, file ownership/disposal, backpressure, timeouts, throttling, DASH/XML and image conversion. Keep existing Polly/HTTP resilience as the one policy owner. Do not add the generator’s retry/circuit-breaker helpers; if replacing transport policy with Microsoft.Extensions.Http.Resilience, do that as a separate change with retry parity checks (including no automatic PIN/sign-in retry, caller cancellation, and per-host circuit isolation).

## Generation gate

Validate the input in the [specification repository](https://github.com/OpenPlexApi/OpenPlexApi.Specification) with `bun run test:spec`. For isolated SDK regeneration, use the [pinned SDK workflow](https://github.com/OpenPlexApi/OpenPlexApi.CSharp.SDK/blob/v0.2.1-preview/.github/workflows/regenerate.yml), not the Reaparr build. On scheduled update PRs, compare old/new **projected** OpenAPI via [oasdiff](https://github.com/oasdiff/oasdiff), review semantic changes and generated source, build .NET and run contract tests.

Do not regenerate in application build or runtime. Keep prototype output ignored. For production, prefer checked-in generated sources after license clearance so ordinary builds remain offline and diffs are visible; CI regenerate twice into clean trees, compare hashes, and compare with checked-in output. Separate input upgrade PRs from generator upgrade PRs. Reconsider DTO-only generation when the maintained template delta or schema compatibility layer costs more than the handwritten equivalents.

## Local OpenAPI Generator pilot

`PlexApi` uses the temporary `src/PlexSdkPilot` project for Plex.tv sign-in, token validation, and resources; and for PMS identity, library sections, media listing and counts, photo traversal, detail metadata, and DASH decisions. The generated client owns the requests. Metadata, photo browse, and DASH decision handlers still decode the original JSON with the existing models to preserve historical browse arrays and numeric stream discriminators. Native media transfers and DASH manifest handling are unchanged. Do not publish this project.

The pilot uses OpenAPI Generator 7.28.0 and the canonical referenced `dist/plex-open-api.yaml` bundle (SHA-256 `fd5d91163165b32f18db2306523e7f9270c0f4d721c2f1f20613b8bd75bfcf3d`). From Reaparr, generate into a fresh output directory with:

```bash
java -jar "$GENERATOR_JAR" generate -i "$PLEX_BUNDLE" -g csharp --library generichost -o "$OUT" \
  -t src/PlexSdkPilot/templates \
  --additional-properties=packageName=Reaparr.PlexSdkPilot,targetFramework=net10.0,nullableReferenceTypes=true,useDateTimeOffset=true,hideGenerationTimestamp=true \
  --model-name-mappings Stream=PlexStream,Error=PlexApiError,MediaContainer=PlexMediaContainer \
  --name-mappings Guid=ExternalGuids,Rating=ExternalRatings \
  --schema-mappings plexDevice-createdAt=DateTimeOffset,plexDevice-lastSeenAt=DateTimeOffset,getServerResources_includeHttps_parameter=int \
  --inline-schema-options RESOLVE_INLINE_ENUMS=true \
  --global-property apiTests=false,modelTests=false,apiDocs=false,modelDocs=false
```

The SDK-owned `generichost` API template is taken from 7.28.0. It bypasses Mustache HTML escaping for query keys, which the HTTP query builder still percent-encodes, and uses the wire representation for path parameters (for example, `video` rather than `Video`). Downloads are unchanged.
