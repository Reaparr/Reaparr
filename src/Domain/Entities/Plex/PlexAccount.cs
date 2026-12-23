namespace Reaparr.Domain;

/// <summary>
/// The Plex Account entity in the database.
/// </summary>
public class PlexAccount : BaseEntity
{
    #region Constructors

    /// <summary>
    /// Initializes a new instance of the <see cref="PlexAccount"/> class.
    /// </summary>
    public PlexAccount() { }

    /// <summary>
    /// Initializes a new instance of the <see cref="PlexAccount"/> class.
    /// </summary>
    /// <param name="username">The username to use.</param>
    /// <param name="password">The password to use.</param>
    public PlexAccount(string username, string password)
    {
        Username = username;
        Password = password;
        IsEnabled = true;
    }

    public PlexAccount(string username, string password, string clientId, string verificationCode = "")
    {
        Username = username;
        Password = password;
        ClientId = clientId;
        VerificationCode = verificationCode;
    }

    #endregion

    #region Properties

    [Column(Order = 1)]
    public required string DisplayName { get; init; }

    [Column(Order = 2)]
    public required string Username { get; init; }

    [Column(Order = 3)]
    public required string Password { get; init; }

    /// <summary>
    /// Gets or sets whether this <see cref="PlexAccount"/> is enabled and that it should be used for downloading media.
    /// </summary>
    [Column(Order = 4)]
    public required bool IsEnabled { get; init; }

    /// <summary>
    /// Gets or sets whether this <see cref="PlexAccount"/> has been validated against the Plex API and contain valid credentials.
    /// </summary>
    [Column(Order = 5)]
    public required bool IsValidated { get; set; }

    [Column(Order = 6)]
    public required DateTime? ValidatedAt { get; set; }

    [Column(Order = 7)]
    public required long PlexId { get; init; }

    [Column(Order = 8)]
    public required string Uuid { get; init; }

    /// <summary>
    /// The unique client identifier used for all PlexApi communication.
    /// </summary>
    [Column(Order = 9)]
    public required string ClientId { get; set; }

    [Column(Order = 10)]
    public required string Title { get; init; }

    [Column(Order = 11)]
    public required string Email { get; init; }

    [Column(Order = 12)]
    public required bool HasPassword { get; init; }

    /// <summary>
    /// The user has the option to provide their own token to authenticate with plex.tv.
    /// This is not the same as the auto-filled AuthenticationToken when provided by the username and password
    /// </summary>
    [Column(Order = 13)]
    public required string CustomAuthenticationToken { get; init; } = string.Empty;

    /// <summary>
    /// The general plex authentication token used to retrieve account data such as the <see cref="PlexServer" />s the
    /// account has access to. This is filled in by the PlexAPI
    /// </summary>
    [Column(Order = 14)]
    public required string AuthenticationToken { get; set; } = string.Empty;

    /// <summary>
    /// If this is a main account then it will get a lower priority when downloading media which a non-main account also has access to.
    /// </summary>
    public required bool IsMain { get; init; }

    /// <summary>
    /// The pass reported by Plex. Unknown until validation establishes the account's entitlements.
    /// </summary>
    [Column(Order = 15)]
    public PlexSubscriptionStatus SubscriptionStatus { get; set; } = PlexSubscriptionStatus.Unknown;

    #region Relationships

    /// <summary>
    /// The associated <see cref="PlexServer"/> this <see cref="PlexAccount"/> has access to.
    /// </summary>
    public ICollection<PlexAccountServer> PlexAccountServers { get; init; } = [];

    /// <summary>
    /// The associated <see cref="PlexLibrary"/> this <see cref="PlexAccount"/> has access to.
    /// </summary>
    public ICollection<PlexAccountLibrary> PlexAccountLibraries { get; init; } = [];

    #endregion

    #region Helpers

    [NotMapped]
    public List<PlexServer> PlexServers =>
        PlexAccountServers.Where(x => x.PlexServer != null).Select(x => x.PlexServer!).ToList();

    [NotMapped]
    public List<PlexLibrary> PlexLibraries =>
        PlexAccountLibraries.Where(x => x.PlexLibrary != null).Select(x => x.PlexLibrary!).ToList();

    public string GetAuthToken => IsAuthTokenMode ? CustomAuthenticationToken : AuthenticationToken;

    public bool HasSameCredentials(PlexAccount other) =>
        GetAuthToken == other.GetAuthToken && Username == other.Username && Password == other.Password;

    /// <summary>
    /// Gets or sets whether this <see cref="PlexAccount"/> is 2FA protected.
    /// </summary>
    [NotMapped]
    public required bool Is2Fa { get; set; }

    /// <summary>
    /// The verification code given by the user if 2FA is enabled.
    /// </summary>
    [NotMapped]
    public required string VerificationCode { get; set; } = string.Empty;

    [NotMapped]
    public bool IsAuthTokenMode => !(Username != string.Empty && Password != string.Empty);

    #endregion

    #endregion

    public static PlexAccount Create(string username, string password) =>
        new()
        {
            Id = 0,
            DisplayName = string.Empty,
            Username = username,
            Password = password,
            IsEnabled = false,
            IsValidated = false,
            ValidatedAt = null,
            PlexId = 0,
            Uuid = string.Empty,
            ClientId = Guid.NewGuid().ToString(),
            Title = string.Empty,
            Email = string.Empty,
            HasPassword = false,
            AuthenticationToken = string.Empty,
            CustomAuthenticationToken = string.Empty,
            IsMain = false,
            PlexAccountServers = [],
            PlexAccountLibraries = [],
            Is2Fa = false,
            VerificationCode = string.Empty,
        };
}
