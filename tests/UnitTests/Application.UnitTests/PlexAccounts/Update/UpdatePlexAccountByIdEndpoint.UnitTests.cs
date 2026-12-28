namespace Reaparr.Application.UnitTests;

public class UpdatePlexAccountByIdEndpointUnitTests
    : BaseEndpointUnitTest<
        UpdatePlexAccountByIdEndpoint,
        UpdatePlexAccountByIdEndpointRequest,
        ResultDTO<PlexAccountDTO>
    >
{
    [Test]
    [Arguments(false, false)]
    [Arguments(false, true)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task ShouldIgnoreClientSubscriptionAndResetOnlyWhenEffectiveTokenChanges(bool tokenOnly, bool replace)
    {
        // Arrange
        await SetupDatabase(93218, config => config.PlexAccountCount = 1);
        await IDbContext.PlexAccounts.ExecuteUpdateAsync(
            s => s.SetProperty(x => x.SubscriptionStatus, PlexSubscriptionStatus.PlexPass),
            CancellationToken
        );
        var original = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        var expectedToken = replace ? "replacement-token" : original.AuthenticationToken;
        original.GetAuthToken.ShouldBe(original.AuthenticationToken);
        original.SubscriptionStatus.ShouldBe(PlexSubscriptionStatus.PlexPass);
        var dto = original.ToDTO() with
        {
            DisplayName = "updated",
            SubscriptionStatus = PlexSubscriptionStatus.RemoteWatchPass,
            Username = tokenOnly ? string.Empty : "user1",
            Password = tokenOnly ? string.Empty : "pass1",
            AuthenticationToken = tokenOnly ? string.Empty : expectedToken,
            CustomAuthenticationToken = tokenOnly ? expectedToken : string.Empty,
        };

        // Act
        var response = await TestEndpointHandleAsync(new UpdatePlexAccountByIdEndpointRequest { PlexAccountDTO = dto });

        // Assert
        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var result = response.Response.ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count, result.StatusCode).ShouldBe((true, 0, StatusCodes.Status200OK));
        var account = result.Value.ShouldNotBeNull();
        var expected = replace ? PlexSubscriptionStatus.Unknown : PlexSubscriptionStatus.PlexPass;
        (account.Id, account.DisplayName, account.SubscriptionStatus).ShouldBe((original.Id, "updated", expected));
        (account.AuthenticationToken, account.CustomAuthenticationToken).ShouldBe(
            (dto.AuthenticationToken, dto.CustomAuthenticationToken)
        );
        var saved = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        (saved.Id, saved.DisplayName, saved.IsAuthTokenMode, saved.GetAuthToken, saved.SubscriptionStatus).ShouldBe(
            (original.Id, "updated", tokenOnly, expectedToken, expected)
        );
        (saved.Username, saved.Password).ShouldBe((dto.Username, dto.Password));
        Mock.Mock<ICommandExecutor>()
            .Verify(x => x.Send(It.IsAny<ValidatePlexTokenCommand>(), It.IsAny<CancellationToken>()), Times.Never());
    }

    [Test]
    public async Task UpdatePlexAccountByIdEndpointRequestValidator_ShouldRejectNullPlexAccountDto()
    {
        // Arrange
        var request = new UpdatePlexAccountByIdEndpointRequest { PlexAccountDTO = null };

        // Act
        var result = await TestEndpointHandleAsync(request);

        // Assert
        result.IsValid.ShouldBeFalse();
        result
            .ValidationErrors.Single()
            .PropertyName.ShouldBe(nameof(UpdatePlexAccountByIdEndpointRequest.PlexAccountDTO));
        result.Response.ShouldBeNull();
        result.Endpoint.HttpContext.Response.Body.Length.ShouldBe(0);
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.PlexAccountChanged(It.IsAny<TelemetryAction>(), It.IsAny<int>(), It.IsAny<PlexAccount?>()),
                Times.Never()
            );
    }

    [Test]
    [Arguments(0, "valid", "user1", "pass1", nameof(PlexAccountDTO.Id))]
    [Arguments(-1, "valid", "user1", "pass1", nameof(PlexAccountDTO.Id))]
    [Arguments(1, "   ", "user1", "pass1", nameof(PlexAccountDTO.DisplayName))]
    [Arguments(1, "valid", "user", "pass1", nameof(PlexAccountDTO.Username))]
    [Arguments(1, "valid", "user1", "pass", nameof(PlexAccountDTO.Password))]
    public async Task ShouldRejectInvalidAccountFieldsWithoutSaving(
        int id,
        string name,
        string username,
        string password,
        string field
    )
    {
        // Arrange
        await SetupDatabase(93221, config => config.PlexAccountCount = 1);
        var original = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        var dto = original.ToDTO() with
        {
            Id = id > 0 ? original.Id : id,
            DisplayName = name,
            Username = username,
            Password = password,
            IsEnabled = !original.IsEnabled,
        };

        // Act
        var result = await TestEndpointHandleAsync(new UpdatePlexAccountByIdEndpointRequest { PlexAccountDTO = dto });

        // Assert
        result.IsValid.ShouldBeFalse();
        result
            .ValidationErrors.Single()
            .PropertyName.ShouldBe($"{nameof(UpdatePlexAccountByIdEndpointRequest.PlexAccountDTO)}.{field}");
        result.Response.ShouldBeNull();
        result.Endpoint.HttpContext.Response.Body.Length.ShouldBe(0);
        var saved = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        (saved.Id, saved.DisplayName, saved.Username, saved.Password, saved.IsEnabled).ShouldBe(
            (original.Id, original.DisplayName, original.Username, original.Password, original.IsEnabled)
        );
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.PlexAccountChanged(It.IsAny<TelemetryAction>(), It.IsAny<int>(), It.IsAny<PlexAccount?>()),
                Times.Never()
            );
    }

    [Test]
    [Arguments("")]
    [Arguments("unused-token")]
    public async Task ShouldRejectValidatedCredentialReplacementWithoutEffectiveToken(string customToken)
    {
        await SetupDatabase(93225, config => config.PlexAccountCount = 1);
        var original = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        var dto = original.ToDTO() with
        {
            Uuid = "replacement-identity",
            IsValidated = true,
            AuthenticationToken = string.Empty,
            CustomAuthenticationToken = customToken,
        };

        var result = await TestEndpointHandleAsync(new UpdatePlexAccountByIdEndpointRequest { PlexAccountDTO = dto });

        result.IsValid.ShouldBeFalse();
        result.ValidationErrors.Single().PropertyName.ShouldBe("PlexAccountDTO.AuthenticationToken");
        result.Response.ShouldBeNull();
        var saved = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        (saved.Uuid, saved.GetAuthToken, saved.IsValidated).ShouldBe(
            (original.Uuid, original.GetAuthToken, original.IsValidated)
        );
        Mock.Mock<ICommandExecutor>().VerifyNoOtherCalls();
        Mock.Mock<ITelemetry>().VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(true)]
    [Arguments(false)]
    public async Task ShouldEmitAccountChangedTelemetry_WhenAccountIsUpdated(bool validated)
    {
        // Arrange
        await SetupDatabase(93219, config =>
        {
            config.PlexAccountCount = 2;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 1;
        });
        using var db = IDbContext;
        var accounts = await db.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var control = accounts[0];
        var original = accounts[1];
        var serverId = await db.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        var libraryId = await db.PlexLibraries.Select(x => x.Id).SingleAsync(CancellationToken);
        var grant = await db.PlexAccountServers.SingleAsync(x => x.PlexAccountId == original.Id, CancellationToken);
        var checkedAt = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var dto = original.ToDTO() with
        {
            DisplayName = "renamed",
            IsValidated = !validated,
            ValidatedAt = validated ? null : checkedAt.AddDays(-1),
            PlexServerAccess = [serverId + 1],
            PlexLibraryAccess = [],
        };
        DateTime? validatedAt = validated ? checkedAt : null;
        await db
            .PlexAccounts.Where(x => x.Id == original.Id)
            .ExecuteUpdateAsync(
                p => p.SetProperty(x => x.IsValidated, validated).SetProperty(x => x.ValidatedAt, validatedAt),
                CancellationToken
            );

        // Act
        var response = await TestEndpointHandleAsync(new UpdatePlexAccountByIdEndpointRequest { PlexAccountDTO = dto });

        // Assert
        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(StatusCodes.Status200OK);
        var result = response.Response.ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count, result.StatusCode).ShouldBe((true, 0, StatusCodes.Status200OK));
        var account = result.Value.ShouldNotBeNull();
        (account.Id, account.DisplayName).ShouldBe((original.Id, "renamed"));
        (account.IsValidated, account.ValidatedAt).ShouldBe((validated, validatedAt));
        account.PlexServerAccess.ShouldBe([serverId]);
        account.PlexLibraryAccess.ShouldBe([libraryId]);
        using var after = IDbContext;
        var saved = await after.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        saved
            .Select(x => (x.Id, x.DisplayName))
            .ShouldBe([(control.Id, control.DisplayName), (original.Id, "renamed")]);
        (saved[0].IsValidated, saved[0].ValidatedAt).ShouldBe((control.IsValidated, control.ValidatedAt));
        (saved[1].IsValidated, saved[1].ValidatedAt).ShouldBe((validated, validatedAt));
        var token = await after.GetPlexServerTokenAsync(serverId, original.Id, CancellationToken);
        token.IsSuccess.ShouldBe(validated);
        if (validated)
        {
            token.Errors.ShouldBeEmpty();
            (token.Value.AuthToken, token.Value.PlexAccountId).ShouldBe((grant.AuthToken, original.Id));
        }
        else
        {
            token.ValueOrDefault.ShouldBeNull();
            token.Errors.Single().Message.ShouldContain("is not validated");
        }
        var servers = await after.PlexAccountServers.OrderBy(x => x.PlexAccountId).ToListAsync(CancellationToken);
        servers
            .Select(x => (x.PlexAccountId, x.PlexServerId))
            .ShouldBe([(control.Id, serverId), (original.Id, serverId)]);
        var libraries = await after.PlexAccountLibraries.OrderBy(x => x.PlexAccountId).ToListAsync(CancellationToken);
        libraries
            .Select(x => (x.PlexAccountId, x.PlexLibraryId))
            .ShouldBe([(control.Id, libraryId), (original.Id, libraryId)]);
        Mock.Mock<ITelemetry>()
            .Verify(
                x =>
                    x.PlexAccountChanged(
                        TelemetryAction.Update,
                        original.Id,
                        It.Is<PlexAccount?>(a => a != null && a.Id == original.Id && a.DisplayName == "renamed")
                    ),
                Times.Once()
            );
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task ShouldRevokeOnlyReplacedIdentityGrants_WhenSavingValidatedCredentials(
        bool replaceIdentity,
        bool failUnlink
    )
    {
        // Arrange
        await SetupDatabase(93223, config =>
        {
            config.PlexAccountCount = 2;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 2;
        });
        using var db = IDbContext;
        await db.PlexAccounts.ExecuteUpdateAsync(
            s => s.SetProperty(x => x.SubscriptionStatus, PlexSubscriptionStatus.PlexPass),
            CancellationToken
        );
        var accounts = await db.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var control = accounts[0];
        var original = accounts[1];
        var serverId = await db.PlexServers.Select(x => x.Id).SingleAsync(CancellationToken);
        var libraries = await db.PlexLibraries.OrderBy(x => x.Id).Select(x => x.Id).ToListAsync(CancellationToken);
        var exclusive = libraries[0];
        var shared = libraries[1];
        foreach (var id in libraries)
            db.LibrarySyncJobQueues.Add(
                new LibrarySyncJobQueue
                {
                    PlexServerId = serverId,
                    PlexLibraryId = id,
                    Priority = 1,
                    Status = LibrarySyncJobStatus.Queued,
                    CreatedAt = DateTime.UnixEpoch,
                }
            );
        await db.SaveChangesAsync(CancellationToken);
        (
            await db
                .PlexAccountLibraries.Where(x => x.PlexAccountId == control.Id && x.PlexLibraryId == exclusive)
                .ExecuteDeleteAsync(CancellationToken)
        ).ShouldBe(1);
        var before = await db.PlexAccountServers.OrderBy(x => x.PlexAccountId).ToListAsync(CancellationToken);
        before
            .Select(x => (x.PlexAccountId, x.PlexServerId))
            .ShouldBe([(control.Id, serverId), (original.Id, serverId)]);
        var links = await db
            .PlexAccountLibraries.OrderBy(x => x.PlexAccountId)
            .ThenBy(x => x.PlexLibraryId)
            .ToListAsync(CancellationToken);
        links
            .Select(x => (x.PlexAccountId, x.PlexLibraryId))
            .ShouldBe([(control.Id, shared), (original.Id, exclusive), (original.Id, shared)]);
        if (failUnlink)
            await ((DbContext)db).Database.ExecuteSqlRawAsync(
                "CREATE TRIGGER RejectServerUnlink BEFORE DELETE ON PlexAccountServers "
                    + "BEGIN SELECT RAISE(ABORT, 'Injected server unlink failure'); END;",
                CancellationToken
            );
        var dto = original.ToDTO() with
        {
            Uuid = replaceIdentity ? "external-id" : original.Uuid,
            PlexId = replaceIdentity ? 123 : original.PlexId,
            AuthenticationToken = "replacement-token",
            PlexServerAccess = [serverId],
            PlexLibraryAccess = [exclusive, shared],
        };
        var revoke = replaceIdentity && !failUnlink;
        var executor = Mock.Mock<ICommandExecutor>();
        executor
            .Setup(x =>
                x.Send(
                    new CancelLibrarySyncJobCommand(exclusive) { ExpectedCreatedAt = DateTime.UnixEpoch },
                    CancellationToken.None
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(revoke ? Times.Once() : Times.Never());
        executor
            .Setup(x => x.Send(new QueueMediaOverviewRebuildCommand(), CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(revoke ? Times.Once() : Times.Never());

        // Act
        var response = await TestEndpointHandleAsync(new UpdatePlexAccountByIdEndpointRequest { PlexAccountDTO = dto });

        // Assert
        response.IsValid.ShouldBeTrue();
        var result = response.Response.ShouldNotBeNull();
        var status = failUnlink ? StatusCodes.Status500InternalServerError : StatusCodes.Status200OK;
        (response.StatusCode, result.StatusCode, result.IsSuccess, result.Errors.Count).ShouldBe(
            (status, status, !failUnlink, failUnlink ? 1 : 0)
        );
        if (failUnlink)
            result.Value.ShouldBeNull();
        else
        {
            var saved = result.Value.ShouldNotBeNull();
            (saved.Id, saved.Uuid, saved.PlexId, saved.SubscriptionStatus).ShouldBe(
                (original.Id, dto.Uuid, dto.PlexId, PlexSubscriptionStatus.Unknown)
            );
            saved.PlexServerAccess.ShouldBe(revoke ? [] : [serverId]);
            saved.PlexLibraryAccess.Order().ShouldBe(revoke ? [] : libraries);
        }
        using var after = IDbContext;
        var persisted = await after.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        persisted
            .Select(x => (x.Id, x.Uuid, x.PlexId, x.GetAuthToken, x.SubscriptionStatus))
            .ShouldBe([
                (control.Id, control.Uuid, control.PlexId, control.GetAuthToken, PlexSubscriptionStatus.PlexPass),
                failUnlink
                    ? (
                        original.Id,
                        original.Uuid,
                        original.PlexId,
                        original.GetAuthToken,
                        PlexSubscriptionStatus.PlexPass
                    )
                    : (original.Id, dto.Uuid, dto.PlexId, dto.AuthenticationToken, PlexSubscriptionStatus.Unknown),
            ]);
        var grants = await after
            .PlexAccountServers.IgnoreQueryFilters()
            .OrderBy(x => x.PlexAccountId)
            .ToListAsync(CancellationToken);
        grants
            .Select(x => (x.PlexAccountId, x.PlexServerId, x.AuthToken))
            .ShouldBe(
                before
                    .Where(x => !revoke || x.PlexAccountId == control.Id)
                    .Select(x => (x.PlexAccountId, x.PlexServerId, x.AuthToken))
            );
        var remaining = await after
            .PlexAccountLibraries.IgnoreQueryFilters()
            .OrderBy(x => x.PlexAccountId)
            .ThenBy(x => x.PlexLibraryId)
            .ToListAsync(CancellationToken);
        remaining
            .Select(x => (x.PlexAccountId, x.PlexServerId, x.PlexLibraryId))
            .ShouldBe(
                links
                    .Where(x => !revoke || x.PlexAccountId == control.Id)
                    .Select(x => (x.PlexAccountId, x.PlexServerId, x.PlexLibraryId))
            );
        (await after.PlexLibraryAccessHistoryEvents.AnyAsync(CancellationToken)).ShouldBeFalse();
        executor.Verify();
        executor.VerifyNoOtherCalls();
        var telemetry = Mock.Mock<ITelemetry>();
        telemetry.Verify(
            x =>
                x.PlexAccountChanged(
                    TelemetryAction.Update,
                    original.Id,
                    It.Is<PlexAccount?>(a => a != null && a.Id == original.Id && a.Uuid == dto.Uuid)
                ),
            failUnlink ? Times.Never() : Times.Once()
        );
        telemetry.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(false, true)]
    public async Task ShouldRetryOnlyUnfinishedCancellations_WhenSavingTheReplacementAgain(
        bool restoreAccess,
        bool restart
    )
    {
        // Arrange
        await SetupDatabase(93224, config =>
        {
            config.PlexAccountCount = 1;
            config.PlexServerCount = 1;
            config.PlexMovieLibraryCount = 2;
        });
        using var db = IDbContext;
        var account = await db.PlexAccounts.SingleAsync(CancellationToken);
        var server = await db.PlexAccountServers.SingleAsync(CancellationToken);
        var links = await db.PlexAccountLibraries.OrderBy(x => x.PlexLibraryId).ToListAsync(CancellationToken);
        links
            .Select(x => (x.PlexAccountId, x.PlexServerId))
            .ShouldBe([(account.Id, server.PlexServerId), (account.Id, server.PlexServerId)]);
        var failed = links[0].PlexLibraryId;
        var completed = links[1].PlexLibraryId;
        foreach (var link in links)
            db.LibrarySyncJobQueues.Add(
                new LibrarySyncJobQueue
                {
                    PlexServerId = server.PlexServerId,
                    PlexLibraryId = link.PlexLibraryId,
                    Status = LibrarySyncJobStatus.Processing,
                    CreatedAt = DateTime.UnixEpoch,
                    Priority = 1,
                }
            );
        await db.SaveChangesAsync(CancellationToken);
        var request = new UpdatePlexAccountByIdEndpointRequest
        {
            PlexAccountDTO = account.ToDTO() with { Uuid = "new-identity", AuthenticationToken = "new-token" },
        };
        var executor = Mock.Mock<ICommandExecutor>();
        var failedCommand = new CancelLibrarySyncJobCommand(failed) { ExpectedCreatedAt = DateTime.UnixEpoch };
        executor
            .SetupSequence(x => x.Send(failedCommand, CancellationToken.None))
            .ReturnsAsync(Result.Fail("Sync did not stop"))
            .ReturnsAsync(Result.Ok());
        executor
            .Setup(x =>
                x.Send(
                    new CancelLibrarySyncJobCommand(completed) { ExpectedCreatedAt = DateTime.UnixEpoch },
                    CancellationToken.None
                )
            )
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());
        executor
            .Setup(x => x.Send(new QueueMediaOverviewRebuildCommand(), CancellationToken.None))
            .ReturnsAsync(Result.Ok())
            .Verifiable(Times.Once());

        // Act
        var first = await TestEndpointHandleAsync(request);

        // Assert
        first.IsValid.ShouldBeTrue();
        var partial = first.Response.ShouldNotBeNull();
        (first.StatusCode, partial.StatusCode, partial.IsSuccess).ShouldBe((500, 500, false));
        var error = partial.Errors.Single();
        error.Message.ShouldContain("Account saved");
        error.Reasons.Single().Message.ShouldBe("Sync did not stop");
        var saved = partial.Value.ShouldNotBeNull();
        (saved.Id, saved.Uuid, saved.AuthenticationToken).ShouldBe((account.Id, "new-identity", "new-token"));
        saved.PlexLibraryAccess.ShouldBeEmpty();
        saved.PlexServerAccess.ShouldBeEmpty();
        var persisted = await db.PlexAccounts.SingleAsync(CancellationToken);
        (persisted.Uuid, persisted.AuthenticationToken).ShouldBe((saved.Uuid, saved.AuthenticationToken));
        (await db.PlexAccountLibraries.AnyAsync(CancellationToken)).ShouldBeFalse();
        (await db.PlexAccountServers.AnyAsync(CancellationToken)).ShouldBeFalse();
        var pending = db.LibrarySyncJobQueues.Where(x => x.PendingCancellationAccountId == account.Id);
        (await pending.Select(x => x.PlexLibraryId).SingleAsync(CancellationToken)).ShouldBe(failed);
        if (restart)
        {
            var recoveredAt = DateTime.UnixEpoch.AddHours(1);
            await db
                .LibrarySyncJobQueues.Where(x => x.Status == LibrarySyncJobStatus.Processing)
                .ResetJobsToQueuedAsync(CancellationToken, createdAt: recoveredAt);
            var recovered = await pending.SingleAsync(CancellationToken);
            (recovered.PlexLibraryId, recovered.Status, recovered.CreatedAt).ShouldBe(
                (failed, LibrarySyncJobStatus.Queued, recoveredAt)
            );
            executor
                .Setup(x =>
                    x.Send(
                        new CancelLibrarySyncJobCommand(failed) { ExpectedCreatedAt = recoveredAt },
                        CancellationToken.None
                    )
                )
                .ReturnsAsync(Result.Ok())
                .Verifiable(Times.Once());
        }
        if (restoreAccess)
        {
            db.PlexAccountServers.Add(server);
            db.PlexAccountLibraries.Add(links[0]);
            await db.SaveChangesAsync(CancellationToken);
            (await db.PlexLibraries.WhereCanSync(db).Select(x => x.Id).SingleAsync(CancellationToken)).ShouldBe(failed);
        }

        var retry = await TestEndpointHandleAsync(request);
        var result = retry.Response.ShouldNotBeNull();
        (retry.StatusCode, result.IsSuccess, result.Errors.Count).ShouldBe((StatusCodes.Status200OK, true, 0));
        result.Value.ShouldNotBeNull().Uuid.ShouldBe(saved.Uuid);
        (await pending.AnyAsync(CancellationToken)).ShouldBeFalse();
        executor.Verify(
            x => x.Send(failedCommand, CancellationToken.None),
            restoreAccess || restart ? Times.Once() : Times.Exactly(2)
        );
        executor.Verify();
        executor.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldRejectAnotherAccountsUuidWithoutChangingEitherAccount()
    {
        // Arrange
        await SetupDatabase(93222, config => config.PlexAccountCount = 2);
        var before = await IDbContext.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        var owner = before[0];
        var target = before[1];
        target.Uuid.ShouldNotBe(owner.Uuid);
        var dto = target.ToDTO() with
        {
            Uuid = owner.Uuid,
            DisplayName = "conflicting update",
            AuthenticationToken = "replacement-token",
        };

        // Act
        var outcome = await TestEndpointHandleAsync(new UpdatePlexAccountByIdEndpointRequest { PlexAccountDTO = dto });

        // Assert
        outcome.IsValid.ShouldBeTrue();
        outcome.StatusCode.ShouldBe(StatusCodes.Status400BadRequest);
        var result = outcome.Response.ShouldNotBeNull();
        (result.IsSuccess, result.StatusCode).ShouldBe((false, StatusCodes.Status400BadRequest));
        result.Errors.Single().Message.ShouldContain("UUID");
        result.Value.ShouldBeNull();
        var saved = await IDbContext.PlexAccounts.OrderBy(x => x.Id).ToListAsync(CancellationToken);
        saved
            .Select(x => (x.Id, x.Uuid, x.DisplayName, x.GetAuthToken))
            .ShouldBe(before.Select(x => (x.Id, x.Uuid, x.DisplayName, x.GetAuthToken)));
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.PlexAccountChanged(It.IsAny<TelemetryAction>(), It.IsAny<int>(), It.IsAny<PlexAccount?>()),
                Times.Never()
            );
    }

    [Test]
    public async Task ShouldReturnNotFound_WhenAccountDoesNotExist()
    {
        // Arrange
        await SetupDatabase(93220, config => config.PlexAccountCount = 1);
        var original = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        var dto = original.ToDTO();
        dto.Id = original.Id + 1;
        dto.DisplayName = "must not be saved";

        // Act
        var response = await TestEndpointHandleAsync(new UpdatePlexAccountByIdEndpointRequest { PlexAccountDTO = dto });

        // Assert
        response.IsValid.ShouldBeTrue();
        response.StatusCode.ShouldBe(StatusCodes.Status404NotFound);
        var result = response.Response.ShouldNotBeNull();
        (result.IsSuccess, result.Errors.Count, result.StatusCode).ShouldBe((false, 1, StatusCodes.Status404NotFound));
        result.Value.ShouldBeNull();
        var saved = await IDbContext.PlexAccounts.SingleAsync(CancellationToken);
        (saved.Id, saved.DisplayName, saved.Uuid).ShouldBe((original.Id, original.DisplayName, original.Uuid));
        Mock.Mock<ITelemetry>()
            .Verify(
                x => x.PlexAccountChanged(It.IsAny<TelemetryAction>(), It.IsAny<int>(), It.IsAny<PlexAccount?>()),
                Times.Never()
            );
    }
}
