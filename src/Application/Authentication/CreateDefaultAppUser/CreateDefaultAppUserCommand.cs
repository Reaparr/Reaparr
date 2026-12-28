using Microsoft.AspNetCore.Identity;

namespace Reaparr.Application;

public record CreateDefaultAppUserCommand : ICommand<Result<bool>>;

public class CreateDefaultAppUserCommandValidator : AbstractValidator<CreateDefaultAppUserCommand>
{
    public CreateDefaultAppUserCommandValidator()
    {
        RuleFor(x => x).NotNull();
    }
}

public class CreateDefaultAppUserCommandHandler : ICommandHandler<CreateDefaultAppUserCommand, Result<bool>>
{
    private readonly ILogger _log;
    private readonly IAuthenticationSettings _authenticationSettings;
    private readonly IUserService _userService;
    private readonly IRoleService _roleService;

    public CreateDefaultAppUserCommandHandler(
        ILogger log,
        IAuthenticationSettings authenticationSettings,
        IUserService userService,
        IRoleService roleService
    )
    {
        _log = log.ForContext<CreateDefaultAppUserCommandHandler>();
        _authenticationSettings = authenticationSettings;
        _userService = userService;
        _roleService = roleService;
    }

    public async Task<Result<bool>> ExecuteAsync(
        CreateDefaultAppUserCommand command,
        CancellationToken cancellationToken
    )
    {
        var adminRole = DefaultUserAppCredentials.DefaultAdminRole;
        if (!await _roleService.RoleExistsAsync(adminRole))
        {
            var roleResult = await _roleService.CreateAsync(new IdentityRole(adminRole));
            if (!roleResult.Succeeded)
                return Result.Fail(roleResult.Errors.Select(e => e.Description)).LogError();
        }

        var reset = _authenticationSettings.ResetCredentials;
        var user = await _userService.GetFirstUserAsync(cancellationToken);
        if (user is not null)
        {
            if (!reset)
                return Result.Ok(false);

            _log.Here().Warning("Resetting the Reaparr app credentials");
            var deleteResult = await _userService.DeleteAsync(user);
            if (!deleteResult.Succeeded)
                return Result.Fail(deleteResult.Errors.Select(e => e.Description)).LogError();
        }
        var defaultUsername = DefaultUserAppCredentials.DefaultUsername;
        var defaultPassword = DefaultUserAppCredentials.DefaultPassword;
        var defaultUser = new AppUser
        {
            UserName = defaultUsername,
            Email = "admin@default.email.com",
            TwoFactorEnabled = false,
            EmailConfirmed = true,
        };

        var createResult = await _userService.CreateAsync(defaultUser, defaultPassword);
        if (!createResult.Succeeded)
            return Result.Fail(createResult.Errors.Select(e => e.Description)).LogError();

        var assignment = await _userService.AddToRoleAsync(defaultUser, adminRole);
        if (!assignment.Succeeded)
        {
            // A partial first-run account would be mistaken for an initialized user on the next boot.
            var failure = Result.Fail(assignment.Errors.Select(e => e.Description));
            var cleanup = await _userService.DeleteAsync(defaultUser);
            if (!cleanup.Succeeded)
                failure.WithErrors(cleanup.Errors.Select(e => e.Description));
            return failure.LogError();
        }

        _log.Here()
            .Warning("Created the default Reaparr app user {DefaultUserName}. Change its credentials", defaultUsername);
        if (reset)
            _authenticationSettings.ResetCredentials = false;

        return Result.Ok(!reset);
    }
}
