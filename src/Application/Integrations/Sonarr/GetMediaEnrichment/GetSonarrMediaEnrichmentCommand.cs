namespace Reaparr.Application;

public sealed record GetSonarrMediaEnrichmentCommand(string Name, string BaseUrl, string ApiKey, int TvdbId)
    : ICommand<Result<ManagedTitle>>;

public sealed class GetSonarrMediaEnrichmentCommandValidator : AbstractValidator<GetSonarrMediaEnrichmentCommand>
{
    public GetSonarrMediaEnrichmentCommandValidator()
    {
        RuleFor(x => x.TvdbId).GreaterThan(0);
        RuleFor(x => x.ApiKey).NotEmpty();
        RuleFor(x => x.BaseUrl).NotEmpty();
    }
}

public sealed class GetSonarrMediaEnrichmentCommandHandler
    : ICommandHandler<GetSonarrMediaEnrichmentCommand, Result<ManagedTitle>>
{
    private readonly ISonarrHttpClientFactory _clientFactory;

    public GetSonarrMediaEnrichmentCommandHandler(ISonarrHttpClientFactory clientFactory) =>
        _clientFactory = clientFactory;

    public async Task<Result<ManagedTitle>> ExecuteAsync(
        GetSonarrMediaEnrichmentCommand command,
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
            return Result.Fail<ManagedTitle>("Invalid Sonarr URL").LogError();
        var clientResult = _clientFactory.Create(command.BaseUrl, command.ApiKey);
        if (clientResult.IsCancelledOrFailed)
            return clientResult.LogIfFailed().ToResult();
        using var client = clientResult.Value;
        var response = await Result.Try(() =>
            client.GetFromJsonAsync<SonarrSeries?[]>("api/v3/series?tvdbId=" + command.TvdbId, cancellationToken)
        );
        if (response.IsCancelledOrFailed)
            return response.LogIfFailed().ToResult();
        if (response.Value is null)
            return Result.Fail<ManagedTitle>("Sonarr returned no series list.").LogError();
        var label = command.Name == "Sonarr" ? "Sonarr" : $"Sonarr ({command.Name})";
        var root = uri.AbsoluteUri.TrimEnd('/');
        if (response.Value.Length == 0)
            return Result.Ok(
                new ManagedTitle(
                    new PlexMediaLinkDTO { Label = label, Url = $"{root}/add/new?term=tvdb%3A{command.TvdbId}" }
                )
            );
        var item = response.Value.FirstOrDefault(x => x?.TvdbId == command.TvdbId);
        if (
            item?.TitleSlug is not { Length: > 0 } slug
            || slug is "." or ".."
            || slug.Contains('/')
            || slug.Contains('\\')
            || string.IsNullOrWhiteSpace(slug)
        )
            return Result.Fail<ManagedTitle>("Sonarr media lookup did not return a safe matching title").LogError();
        return Result.Ok(
            new ManagedTitle(
                new PlexMediaLinkDTO { Label = label, Url = $"{root}/series/{Uri.EscapeDataString(slug)}" },
                item.Status,
                item.Network,
                item.Runtime is > 0 ? item.Runtime : null,
                item.Ended ? item.LastAired?.Year : null
            )
        );
    }

    private sealed record SonarrSeries(
        int TvdbId,
        string? TitleSlug,
        string? Status,
        string? Network,
        int? Runtime,
        bool Ended,
        DateTimeOffset? LastAired
    );
}
