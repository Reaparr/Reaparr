---
name: reaparr-command-handler-patterns
description: Use when creating, changing or reviewing Reaparr backend commands, handlers, validators, Result propagation and ICommandExecutor dispatch.
---

# Reaparr Command/Handler Patterns

## Required First Skill

Load `reaparr-backend` before this skill. It owns shared backend tooling, architecture, build/test commands, and verification gates.

## Overview

Use this skill for Reaparr's command pipeline built on FastEndpoints + FluentResults.

Original FastEndpoints command-bus reference:
- https://fast-endpoints.com/docs/command-bus#_1-define-a-command

The project convention is:
- command record implements `ICommand<Result>` or `ICommand<Result<T>>`
- validator derives from `AbstractValidator<TCommand>`
- handler implements `ICommandHandler<TCommand, Result>` or `ICommandHandler<TCommand, Result<T>>`
- handler returns `Result.Ok(...)` / `Result.Fail(...)` (never `null`)

## Upstream vs Reaparr

FastEndpoints upstream examples often use plain return types on commands (for example `ICommand<UserDto>`).

In Reaparr, prefer wrapping command outcomes in FluentResults:
- `ICommand<Result>` for non-payload commands
- `ICommand<Result<T>>` for payload commands

This keeps validation/error middleware and handler composition consistent with the rest of the codebase.

## When to Use

Use this skill when:
- creating or reviewing a command/handler pair in `Application`, its feature jobs, `PlexApi` or another backend project
- adding validation rules for a command
- wiring command-to-command dispatch with `ICommandExecutor`
- updating existing handlers to follow Reaparr Result/logging conventions

For endpoint inheritance and organization, use `reaparr-backend`; for frontend work, use the matching frontend skill.

## Required Structure

### 1) Command record

- Use a record implementing `ICommand<Result>` or `ICommand<Result<T>>`.
- Keep command properties minimal and explicit.
- If the command is consumed across projects, place the record in a `*.Contracts` project and handler in the implementation project.

Example references:
- `src/Application/PlexDownloads/Start/StartDownloadTaskCommand.cs`
- `src/Application.Contracts/PlexDownloads/Stop/StopDownloadTaskCommand.cs`

### 2) Validator

- Always create an `AbstractValidator<TCommand>`.
- Validate the command object for null where appropriate: `RuleFor(x => x).NotNull();`
- Add guard rules for required/invalid inputs (`NotEmpty`, `GreaterThan(0)`, `Must(...)`, etc.).

Example references:
- `src/Application/PlexDownloads/Start/StartDownloadTaskCommand.cs`
- `src/Application/PlexLibraries/_BackgroundJobs/LibrarySync/Commands/QueueLibrarySyncJobCommand.cs`

### 3) Handler

- Implement `ICommandHandler<TCommand, TResult>`.
- Inject only dependencies the operation uses. For direct logging use `ILogger log` and explicit constructor assignment:
  - `_log = log.ForContext<YourHandler>();`
- Prefer `var` for locals.
- Return `Result`/`Result<T>` only; never return `null`.
- Use `ICommandExecutor` for internal command dispatch when composing workflows.

Example references:
- `src/Application/PlexServers/RefreshAccess/RefreshPlexServerAccessCommand.cs`
- `src/Application/PlexLibraries/_BackgroundJobs/LibrarySync/Commands/QueueLibrarySyncJobCommand.cs`
- `src/Domain/_Shared/FastEndpoints/CommandExecutor.cs`

## Error Handling and Result Rules

Follow **Result Handling** in `reaparr-backend`. Do not wrap the whole handler or `_commandExecutor.Send(...)` in `Result.Try` or a manual catch. The pipeline already contains command exceptions. Reserve `Result.Try` for a real, otherwise unhandled exception boundary.

- Trust validator guarantees. Check current state and permissions in the handler, not the same input twice.
- For required work, stop on `IsCancelledOrFailed`, use `LogIfFailed()` and preserve the original errors. Convert only when the enclosing return type differs. Do not throw for handled cancellation or fabricate success after a failed dependency.
- For deliberately best-effort work, log the result without replacing the primary outcome. Do not remove an existing diagnostic just because another layer may log.

## Command Pipeline Notes (Reaparr-specific)

- Commands are executed through `ICommandExecutor.Send(...)`.
- `ValidationPipeline<TRequest, TResponse>` runs the registered validators and returns their failures before invoking the handler. No registered validator means no validation. Direct handler calls bypass this middleware; do not use them to prove invalid-input rejection.
- Both middleware and executor require `TResponse : ResultBase, new()`. The middleware converts exceptions from `next()` to `ExceptionalError`; the executor also contains failures during resolution, validation and scope disposal.
- Await dispatch. Nested commands reuse the current operation, HTTP dispatch borrows request services, and top-level background dispatch owns an async scope. This governs disposal, not transaction sharing or reuse of transient DbContexts. Do not capture a scoped dependency in detached work or bypass the resolver with direct handler execution. See `tests/UnitTests/AppHost.UnitTests/CommandExecutor.UnitTests.cs`.

References:
- `src/Domain/_Shared/FastEndpoints/ICommandExecutor.cs`
- `src/Application.Contracts/_Shared/FastEndpoints/Pipelines/ValidationPipeline.cs`

## Composition examples

For required discovery, as in `RefreshPlexServerAccessCommandHandler`, handle any domain-specific recovery first. Otherwise guard before reading the payload:

```csharp
var result = await _commandExecutor.Send(new GetAccessiblePlexServersCommand(plexAccountId), cancellationToken);
if (result.IsCancelledOrFailed)
    return result.ToResult().LogIfFailed();

var discovery = result.Value;
```

For a best-effort dispatch **after durable admission**, as in `QueueLibrarySyncJobCommandHandler`, a failed wake-up does not undo the queued work:

```csharp
var dispatchResult = await _commandExecutor.Send(new CheckQueuedPlexLibraryToSyncCommand(), cancellationToken);
dispatchResult.LogIfFailed();
```

When reviewing, check what was actually persisted and what the caller was promised before choosing between these flows. Do not copy the second pattern for required work.

## Common Mistakes to Avoid

- Using `ILogger<T>` directly instead of repo convention (`ILogger` + `ForContext<THandler>()`).
- Omitting validator classes for commands.
- Returning `null` or raw values where `Result`/`Result<T>` is expected.
- Applying one token rule to every call. Follow the backend skill's cost and cleanup rules; preserve deliberate `CancellationToken.None` and propagate the caller token for cancellable work.
- Putting shared command records in implementation projects when they belong in `*.Contracts`.
