using System.Globalization;

namespace Reaparr.PlexApi;

public partial class GetLibraryMediaFromPlexApiCommandHandler
{
    private static bool IsPhotoChildrenKey(string? key)
    {
        var path = key.AsSpan();
        var queryIndex = path.IndexOf('?');
        if (queryIndex >= 0)
            path = path[..queryIndex];
        return path.TrimEnd('/').EndsWith("/children", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryGetPhotoAlbumNavigation(string? key, out PhotoAlbumNavigation navigation)
    {
        navigation = null!;
        if (!TryGetReturnedPhotoRoute(key, out var path, out var query))
            return false;

        const string prefix = "/library/metadata/";
        const string suffix = "/children";
        if (
            path.Length <= prefix.Length + suffix.Length
            || !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            || !path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)
        )
            return false;

        var idText = path.AsSpan(prefix.Length, path.Length - prefix.Length - suffix.Length);
        if (
            !int.TryParse(idText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var requestId)
            || requestId <= 0
        )
            return false;

        navigation = new PhotoAlbumNavigation(requestId, query, BuildPhotoNavigationIdentity(path, query));
        return true;
    }

    private static bool TryGetPhotoFolderNavigation(string? key, long sectionId, out PhotoFolderNavigation navigation)
    {
        navigation = null!;
        if (!TryGetReturnedPhotoRoute(key, out var path, out var query))
            return false;

        var expectedPath = $"/library/sections/{sectionId}/folder";
        if (!string.Equals(path, expectedPath, StringComparison.OrdinalIgnoreCase))
            return false;

        var parentIndex = query.FindIndex(x => x.Key.Equals("parent", StringComparison.OrdinalIgnoreCase));
        if (parentIndex < 0 || string.IsNullOrWhiteSpace(query[parentIndex].Value))
            return false;
        if (query.FindIndex(parentIndex + 1, x => x.Key.Equals("parent", StringComparison.OrdinalIgnoreCase)) >= 0)
            return false;

        var parent = query[parentIndex].Value;
        var identity = BuildPhotoNavigationIdentity(path, query);
        query.RemoveAt(parentIndex);
        navigation = new PhotoFolderNavigation(parent, query, identity);
        return true;
    }

    private static bool TryGetReturnedPhotoRoute(
        string? key,
        out string path,
        out List<KeyValuePair<string, string>> query
    )
    {
        path = string.Empty;
        query = [];
        if (string.IsNullOrWhiteSpace(key) || !key.StartsWith("/", StringComparison.Ordinal))
            return false;

        var queryIndex = key.IndexOf('?', StringComparison.Ordinal);
        path = (queryIndex < 0 ? key : key[..queryIndex]).TrimEnd('/');
        if (path.Length == 0)
            return false;
        if (queryIndex < 0)
            return true;

        var rawQuery = key.AsSpan(queryIndex + 1);
        if (rawQuery.IsEmpty)
            return false;
        foreach (var segment in rawQuery.Split('&'))
        {
            var parameter = rawQuery[segment];
            if (parameter.IsEmpty)
                continue;
            var separator = parameter.IndexOf('=');
            if (separator <= 0)
                return false;

            var name = Uri.UnescapeDataString(parameter[..separator]);
            if (string.IsNullOrWhiteSpace(name) || IsPhotoCredentialArgument(name))
                return false;
            if (IsPhotoPagingArgument(name))
                continue;
            query.Add(new KeyValuePair<string, string>(name, Uri.UnescapeDataString(parameter[(separator + 1)..])));
        }

        return true;
    }

    private static string BuildPhotoNavigationIdentity(
        string path,
        IReadOnlyCollection<KeyValuePair<string, string>> query
    ) =>
        query.Count == 0
            ? path
            : $"{path}?{string.Join(
                "&",
                query
                    .OrderBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
                    .ThenBy(x => x.Key, StringComparer.Ordinal)
                    .ThenBy(x => x.Value, StringComparer.Ordinal)
                    .Select(x => $"{Uri.EscapeDataString(x.Key)}={Uri.EscapeDataString(x.Value)}")
            )}";

    private static bool IsPhotoPagingArgument(string name) =>
        name.Equals("X-Plex-Container-Start", StringComparison.OrdinalIgnoreCase)
        || name.Equals("X-Plex-Container-Size", StringComparison.OrdinalIgnoreCase);

    private static bool IsPhotoCredentialArgument(string name) =>
        name.Equals("X-Plex-Token", StringComparison.OrdinalIgnoreCase)
        || name.Equals("token", StringComparison.OrdinalIgnoreCase)
        || name.Equals("authToken", StringComparison.OrdinalIgnoreCase);

    private const string PHOTO_ROOT_PARENT_TOKEN = "<root>";

    private sealed record PhotoFolderNavigation(
        string? Parent,
        IReadOnlyList<KeyValuePair<string, string>> AdditionalQuery,
        string Identity
    );

    private sealed record PhotoAlbumNavigation(
        int RequestId,
        IReadOnlyList<KeyValuePair<string, string>> AdditionalQuery,
        string Identity
    );
}
