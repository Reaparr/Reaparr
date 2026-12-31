namespace Reaparr.Application;

public sealed record GetRadarrMediaEnrichmentCommand(string Name, string BaseUrl, string ApiKey, int TmdbId)
    : ICommand<Result<ManagedTitle>>;

public sealed class GetRadarrMediaEnrichmentCommandValidator : AbstractValidator<GetRadarrMediaEnrichmentCommand>
{
    public GetRadarrMediaEnrichmentCommandValidator()
    {
        RuleFor(x => x.TmdbId).GreaterThan(0);
        RuleFor(x => x.ApiKey).NotEmpty();
        RuleFor(x => x.BaseUrl).NotEmpty();
    }
}

public sealed class GetRadarrMediaEnrichmentCommandHandler
    : ICommandHandler<GetRadarrMediaEnrichmentCommand, Result<ManagedTitle>>
{
    private readonly IRadarrHttpClientFactory _clientFactory;

    public GetRadarrMediaEnrichmentCommandHandler(IRadarrHttpClientFactory clientFactory) =>
        _clientFactory = clientFactory;

    public async Task<Result<ManagedTitle>> ExecuteAsync(
        GetRadarrMediaEnrichmentCommand command,
        CancellationToken cancellationToken
    )
    {
        if (
            !Uri.TryCreate(command.BaseUrl, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")
            || uri.UserInfo.Length != 0
            || uri.Query.Length != 0
            || uri.Fragment.Length != 0
        )
            return Result.Fail<ManagedTitle>("Invalid Radarr URL").LogError();
        var clientResult = _clientFactory.Create(command.BaseUrl, command.ApiKey);
        if (clientResult.IsCancelledOrFailed)
            return clientResult.LogIfFailed().ToResult();
        using var client = clientResult.Value;
        var response = await Result.Try(() =>
            client.GetFromJsonAsync<RadarrMovie?[]>("api/v3/movie?tmdbId=" + command.TmdbId, cancellationToken)
        );
        if (response.IsCancelledOrFailed)
            return response.LogIfFailed().ToResult();
        if (response.Value is null)
            return Result.Fail<ManagedTitle>("Radarr returned no movie list.").LogError();
        var label = command.Name == "Radarr" ? "Radarr" : $"Radarr ({command.Name})";
        var root = uri.AbsoluteUri.TrimEnd('/');
        if (response.Value.Length == 0)
            return Result.Ok(
                new ManagedTitle(
                    new PlexMediaLinkDTO { Label = label, Url = $"{root}/add/new?term=tmdb%3A{command.TmdbId}" }
                )
            );
        var item = response.Value.FirstOrDefault(x => x?.TmdbId == command.TmdbId);
        if (
            item?.TitleSlug is not { Length: > 0 } slug
            || slug is "." or ".."
            || slug.Contains('/')
            || slug.Contains('\\')
            || string.IsNullOrWhiteSpace(slug)
        )
            return Result.Fail<ManagedTitle>("Radarr media lookup did not return a safe matching title").LogError();
        return Result.Ok(
            new ManagedTitle(new PlexMediaLinkDTO { Label = label, Url = $"{root}/movie/{Uri.EscapeDataString(slug)}" })
        );
    }

    private sealed record RadarrMovie(int TmdbId, string? TitleSlug);
}
