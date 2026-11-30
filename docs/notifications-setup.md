# External notification integrations

Open **Settings → Integrations**, click **+**, and choose **Webhook** or **Apprise**. Enter the destination in **Connection & credentials**, choose events in **Notification types**, then click **Save** in the dialog footer. Each integration has its own credentials and event selections and can be enabled or disabled independently. A category checkbox selects or clears the whole category and shows a mixed state when only some events are selected.

New integrations start with all notification types selected. Editing an existing integration preserves its saved selection.

Notification types cover background execution, outcomes, and externally observed changes. They do not echo manual server/library enable, disable, removal, destination edits, download queue/stop actions, or sync queue/cancellation actions. Download pause/resume events describe automatic control only. Discovery, actual execution start, completion/failure, access, connectivity, credential, inventory, storage, update and lifecycle observations remain available. Retired event selections are omitted when existing integrations are read and removed from saved settings on their next save.

Download notifications describe saved file statuses, not downloader callbacks. `Queued` → `Downloading` reports `download.started`, including work that was requeued. `AutoPaused` → `Downloading` reports `download.resumed`. `Downloading` → `AutoPaused` and `Moving` → `AutoMovePaused` report `download.paused`, including startup recovery. Manual pause statuses and unchanged writes are silent.

`download.failed` reports authentication, source-unavailable, or integrity failures that the download queue will not retry. A `MoveError` status does not distinguish an intermediate retry from exhaustion, so it does not send an external failure notification.

List all integrations at `GET /api/Integration`. Use `/api/Integration/Webhooks` or `/api/Integration/Apprise` to create one, and the transport route with `/{integrationId}` to read, update, or delete it. Send a test using `/{integrationId}/Test`. Available event choices are at `GET /api/Integration/NotificationEvents`.

Notification URLs and header values are stored in plaintext. Restrict access to the database, its backups, and authenticated integration settings.

## Webhook

Choose **Webhook** and enter an absolute HTTP(S) receiver URL. An optional secret header can be configured by supplying its name and value. Reaparr sends configured header fields; it does not validate header names, values, or whether both fields are supplied. Use HTTPS and send events only to receivers you trust: notification data may contain absolute file paths.

For n8n, copy the production URL from a Webhook node into Reaparr and subscribe to **Download completed**. Read `body.data.filePath` in the trigger, then map Reaparr’s path to the corresponding path in your automation container. Reaparr sends this event after the final move, not when the transfer ends.

## Apprise

Choose **Apprise**, provide the Apprise server base URL and the config ID, and optionally set a tag and secret header name/value. Reaparr does not validate config IDs or header names, values, or whether both header fields are supplied. The header is sent to the configured Apprise server; use HTTPS and a trusted server.

For example, save a `json://automation.example.net/events` destination in Apprise under Config ID `reaparr`, then enter the Apprise base URL and `reaparr` in Reaparr. The Apprise JSON destination places the Reaparr envelope in its `message` string. Parse that string with `JSON.parse(received.message)`. Use direct Webhook if a destination reformats, truncates, or rejects the message.

An isolated compatibility check using Apprise API 2.2.0 and Apprise 2.3.0 matched the direct Webhook object for synthetic Test and server-revocation events. The latter was 53,638 UTF-8 bytes and included 150 libraries, long Unicode names, quotes, backslashes, and nested counts. Neither was rejected or truncated. This verified the Apprise wrapping contract, not the Reaparr producers.

## Testing and delivery

Apprise and Webhook appear in the same grid as Sonarr and Radarr. Click a saved card to edit it or use **Delete** in its footer to remove it. **Check connection** sends a `notification.test` using the current draft without saving. It reports whether the receiving HTTP endpoint accepted the request, not whether downstream automation completed. **Save** does not require a successful check.

The saved `/{integrationId}/Test` API routes send using saved settings, including for disabled integrations. The Connection routes require the destination URL in the request body and, for Apprise, the config ID. They do not look up saved settings or save draft changes. All four routes wait up to ten seconds: HTTP 200 means the receiver accepted the request, 502 means connection failure or upstream rejection, and 504 means the test deadline expired. They do not enqueue a notification or store test history.

Test and Check use a fresh RestSharp client per request and wait for the full receiver response within that deadline. They do not follow redirects or retry.

Each notification envelope includes `instance` with the per-process `instanceRunId`, `version`, `informationalVersion`, `runtimeMode`, `runtimeIdentifier`, and `environment`. Webhook and Apprise receive the same envelope.

Each destination receives one request at a time, with starts at least one second apart. Boot starts the dispatcher before background jobs. `instance.ready` follows successful host startup, and `instance.shutdown_started` is offered before intake closes. Shutdown cancels active sends and discards pending ones without waiting; the shutdown event itself might not arrive.

Consumers should treat event data as untrusted input and map Reaparr file paths to paths accessible in their own environment when needed. Configure workflows, such as n8n, to parse the JSON event and handle duplicate or delayed processing safely.

Storage health is observed when Reaparr lists saved destination folders. Found, missing, and low-space reports describe current conditions and may repeat; Reaparr does not infer recovery without historical evidence. Sonarr and Radarr health are observed at startup or during a saved connection test, and transitions are reported only when the previous saved test establishes the prior condition. Neither is continuous monitoring.
