using Microsoft.AspNetCore.Identity;
using Reaparr.Identity.Contracts;

namespace Reaparr.Application.UnitTests;

public class CreateDefaultAppUserCommandUnitTests : BaseCommandUnitTest<CreateDefaultAppUserCommand>
{
    [Test]
    public async Task ShouldPreserveExistingAccount_WhenNoResetWasRequested()
    {
        // Arrange
        var settings = AuthenticationModule.Create();
        SetupDependencies(builder => builder.RegisterInstance(settings).As<IAuthenticationSettings>());
        var user = new AppUser { UserName = "current-user" };
        var roles = Mock.Mock<IRoleService>();
        roles
            .Setup(x => x.RoleExistsAsync(DefaultUserAppCredentials.DefaultAdminRole))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        var users = Mock.Mock<IUserService>();
        users.Setup(x => x.GetFirstUserAsync(CancellationToken)).ReturnsAsync(user).Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<bool>(new CreateDefaultAppUserCommand());

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBeFalse();
        user.UserName.ShouldBe("current-user");
        settings.ResetCredentials.ShouldBeFalse();
        users.Verify();
        users.VerifyNoOtherCalls();
        roles.Verify();
        roles.VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldLeaveExistingAccountUntouched_WhenAdminRoleCreationFailsDuringReset()
    {
        // Arrange
        var settings = AuthenticationModule.Create();
        settings.ResetCredentials = true;
        SetupDependencies(builder => builder.RegisterInstance(settings).As<IAuthenticationSettings>());
        var roles = Mock.Mock<IRoleService>();
        roles
            .Setup(x => x.RoleExistsAsync(DefaultUserAppCredentials.DefaultAdminRole))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        roles
            .Setup(x =>
                x.CreateAsync(It.Is<IdentityRole>(role => role.Name == DefaultUserAppCredentials.DefaultAdminRole))
            )
            .ReturnsAsync(IdentityResult.Failed(new IdentityError { Description = "role rejected" }))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<bool>(new CreateDefaultAppUserCommand());

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.ShouldHaveSingleItem().Message.ShouldBe("role rejected");
        settings.ResetCredentials.ShouldBeTrue();
        roles.Verify();
        roles.VerifyNoOtherCalls();
        Mock.Mock<IUserService>().VerifyNoOtherCalls();
    }

    [Test]
    public async Task ShouldNotCreateReplacement_WhenExistingAccountDeletionFails()
    {
        // Arrange
        var settings = AuthenticationModule.Create();
        settings.ResetCredentials = true;
        SetupDependencies(builder => builder.RegisterInstance(settings).As<IAuthenticationSettings>());
        var user = new AppUser { UserName = "current-user" };
        var roles = Mock.Mock<IRoleService>();
        roles
            .Setup(x => x.RoleExistsAsync(DefaultUserAppCredentials.DefaultAdminRole))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        var users = Mock.Mock<IUserService>();
        users.Setup(x => x.GetFirstUserAsync(CancellationToken)).ReturnsAsync(user).Verifiable(Times.Once());
        users
            .Setup(x => x.DeleteAsync(user))
            .ReturnsAsync(IdentityResult.Failed(new IdentityError { Description = "delete rejected" }))
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<bool>(new CreateDefaultAppUserCommand());

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.ShouldHaveSingleItem().Message.ShouldBe("delete rejected");
        settings.ResetCredentials.ShouldBeTrue();
        roles.Verify();
        roles.VerifyNoOtherCalls();
        users.Verify();
        users.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false)]
    [Arguments(true)]
    public async Task ShouldPropagateAllCreationErrorsWithoutAssigningARole_WhenUserCreationFails(bool reset)
    {
        // Arrange
        var settings = AuthenticationModule.Create();
        settings.ResetCredentials = reset;
        SetupDependencies(builder => builder.RegisterInstance(settings).As<IAuthenticationSettings>());
        var roles = Mock.Mock<IRoleService>();
        roles
            .Setup(x => x.RoleExistsAsync(DefaultUserAppCredentials.DefaultAdminRole))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        var users = Mock.Mock<IUserService>();
        users.Setup(x => x.GetFirstUserAsync(CancellationToken)).ReturnsAsync((AppUser?)null).Verifiable(Times.Once());
        users
            .Setup(x =>
                x.CreateAsync(
                    It.Is<AppUser>(u => u.UserName == DefaultUserAppCredentials.DefaultUsername),
                    DefaultUserAppCredentials.DefaultPassword
                )
            )
            .ReturnsAsync(
                IdentityResult.Failed(
                    new IdentityError { Description = "invalid name" },
                    new IdentityError { Description = "invalid password" }
                )
            )
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<bool>(new CreateDefaultAppUserCommand());

        // Assert
        result.IsFailed.ShouldBeTrue();
        result.Errors.Select(x => x.Message).ShouldBe(["invalid name", "invalid password"]);
        settings.ResetCredentials.ShouldBe(reset);
        roles.Verify();
        roles.VerifyNoOtherCalls();
        users.Verify();
        users.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    public async Task ShouldRemoveOnlyTheNewAccountAndPreserveErrors_WhenAdminAssignmentFails(
        bool reset,
        bool cleanupFails
    )
    {
        // Arrange
        var settings = AuthenticationModule.Create();
        settings.ResetCredentials = reset;
        SetupDependencies(builder => builder.RegisterInstance(settings).As<IAuthenticationSettings>());
        var roles = Mock.Mock<IRoleService>();
        roles
            .Setup(x => x.RoleExistsAsync(DefaultUserAppCredentials.DefaultAdminRole))
            .ReturnsAsync(true)
            .Verifiable(Times.Once());
        var users = Mock.Mock<IUserService>();
        users.Setup(x => x.GetFirstUserAsync(CancellationToken)).ReturnsAsync((AppUser?)null).Verifiable(Times.Once());
        AppUser? created = null;
        users
            .Setup(x =>
                x.CreateAsync(
                    It.Is<AppUser>(u => u.UserName == DefaultUserAppCredentials.DefaultUsername),
                    DefaultUserAppCredentials.DefaultPassword
                )
            )
            .Callback<AppUser, string>((user, _) => created = user)
            .ReturnsAsync(IdentityResult.Success)
            .Verifiable(Times.Once());
        users
            .Setup(x => x.AddToRoleAsync(It.Is<AppUser>(u => u == created), DefaultUserAppCredentials.DefaultAdminRole))
            .ReturnsAsync(IdentityResult.Failed(new IdentityError { Description = "assignment rejected" }))
            .Verifiable(Times.Once());
        users
            .Setup(x => x.DeleteAsync(It.Is<AppUser>(u => u == created)))
            .ReturnsAsync(
                cleanupFails
                    ? IdentityResult.Failed(new IdentityError { Description = "cleanup rejected" })
                    : IdentityResult.Success
            )
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<bool>(new CreateDefaultAppUserCommand());

        // Assert
        result.IsFailed.ShouldBeTrue();
        result
            .Errors.Select(x => x.Message)
            .ShouldBe(cleanupFails ? new[] { "assignment rejected", "cleanup rejected" } : ["assignment rejected"]);
        settings.ResetCredentials.ShouldBe(reset);
        created.ShouldNotBeNull();
        users.Verify();
        users.VerifyNoOtherCalls();
        roles.Verify();
        roles.VerifyNoOtherCalls();
    }

    [Test]
    [Arguments(true, true)]
    [Arguments(false, true)]
    [Arguments(false, false)]
    public async Task ShouldReportOnlyFreshInstallations_AfterAssigningTheNewAccountToAdmin(
        bool existingAccount,
        bool reset
    )
    {
        // Arrange
        var settings = AuthenticationModule.Create();
        settings.ResetCredentials = reset;
        SetupDependencies(builder => builder.RegisterInstance(settings).As<IAuthenticationSettings>());
        var previous = existingAccount ? new AppUser { UserName = "old-user" } : null;
        var roles = Mock.Mock<IRoleService>();
        roles
            .Setup(x => x.RoleExistsAsync(DefaultUserAppCredentials.DefaultAdminRole))
            .ReturnsAsync(false)
            .Verifiable(Times.Once());
        roles
            .Setup(x =>
                x.CreateAsync(It.Is<IdentityRole>(role => role.Name == DefaultUserAppCredentials.DefaultAdminRole))
            )
            .ReturnsAsync(IdentityResult.Success)
            .Verifiable(Times.Once());
        var users = Mock.Mock<IUserService>();
        users.Setup(x => x.GetFirstUserAsync(CancellationToken)).ReturnsAsync(previous).Verifiable(Times.Once());
        if (previous is not null)
            users.Setup(x => x.DeleteAsync(previous)).ReturnsAsync(IdentityResult.Success).Verifiable(Times.Once());
        AppUser? created = null;
        users
            .Setup(x =>
                x.CreateAsync(
                    It.Is<AppUser>(u =>
                        u != previous
                        && u.UserName == DefaultUserAppCredentials.DefaultUsername
                        && u.EmailConfirmed
                        && !u.TwoFactorEnabled
                    ),
                    DefaultUserAppCredentials.DefaultPassword
                )
            )
            .Callback<AppUser, string>((user, _) => created = user)
            .ReturnsAsync(IdentityResult.Success)
            .Verifiable(Times.Once());
        users
            .Setup(x =>
                x.AddToRoleAsync(
                    It.Is<AppUser>(u => u == created && settings.ResetCredentials == reset),
                    DefaultUserAppCredentials.DefaultAdminRole
                )
            )
            .ReturnsAsync(IdentityResult.Success)
            .Verifiable(Times.Once());

        // Act
        var result = await TestHandlerExecuteAsync<bool>(new CreateDefaultAppUserCommand());

        // Assert
        result.IsSuccess.ShouldBeTrue();
        result.Errors.Count.ShouldBe(0);
        result.Value.ShouldBe(!reset);
        created.ShouldNotBeNull();
        settings.ResetCredentials.ShouldBeFalse();
        roles.Verify();
        roles.VerifyNoOtherCalls();
        users.Verify();
        users.VerifyNoOtherCalls();
    }
}
