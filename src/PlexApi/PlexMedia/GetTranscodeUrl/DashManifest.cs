using System.Xml;
using System.Xml.Linq;

namespace Reaparr.PlexApi;

internal static class DashManifest
{
    private const int MAX_BYTES = 2 * 1024 * 1024;

    public static async Task<DashManifestInfo?> InspectAsync(HttpClient client, string url, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            using var response = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength is 0 or > MAX_BYTES)
                return null;

            await response.Content.LoadIntoBufferAsync(MAX_BYTES, timeout.Token);
            await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var reader = XmlReader.Create(
                stream,
                new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                    MaxCharactersInDocument = MAX_BYTES,
                }
            );
            return Parse(XElement.Load(reader));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or XmlException)
        {
            // The downloader still handles the request. Never log the token-bearing URL or server response.
            return null;
        }
    }

    private static DashManifestInfo? Parse(XElement root)
    {
        if (root.Name.LocalName != "MPD")
            return null;

        var ns = root.Name.Namespace;
        DashRepresentation? video = null;
        DashRepresentation? audio = null;
        foreach (var period in root.Elements(ns + "Period"))
        foreach (var set in period.Elements(ns + "AdaptationSet"))
        foreach (var representation in set.Elements(ns + "Representation"))
        {
            string? Attribute(string name) => (string?)representation.Attribute(name) ?? (string?)set.Attribute(name);
            int? Positive(string name) => int.TryParse(Attribute(name), out var n) && n > 0 ? n : null;

            var type = Attribute("contentType") ?? Attribute("mimeType")?.Split('/')[0];
            var height = Positive("height");
            var width = Positive("width");
            type ??=
                height != null || width != null ? "video"
                : Attribute("audioSamplingRate") != null ? "audio"
                : null;
            if (type is not ("video" or "audio"))
                continue;

            // Reaparr requests --quality best. Keep each representation's attributes together.
            ref var best = ref (type == "video" ? ref video : ref audio);
            var bandwidth = Positive("bandwidth");
            if (best != null && (best.Bandwidth ?? 0, best.Height ?? 0).CompareTo((bandwidth ?? 0, height ?? 0)) >= 0)
                continue;

            var codec = Attribute("codecs");
            if (
                codec is not { Length: > 0 and <= 96 }
                || !codec.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or ',' or ' ')
            )
                codec = null;
            best = new DashRepresentation(width, height, codec, bandwidth);
        }

        return video == null && audio == null ? null : new DashManifestInfo(video, audio);
    }
}
