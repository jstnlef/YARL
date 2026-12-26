using System.Net.Http;
using System.Text.RegularExpressions;

namespace YARL.Experiments;

// Use a credential-free client with redirects disabled and the provider base URL ending in '/'.
public static partial class ReplayRequest
{
    [GeneratedRegex(@"\A[A-Za-z0-9_~-][A-Za-z0-9._~-]*(/[A-Za-z0-9_~-][A-Za-z0-9._~-]*)*\z")]
    private static partial Regex RelativePath();

    public static HttpRequestMessage? Create(string? replayUrl) =>
        replayUrl != null && RelativePath().IsMatch(replayUrl)
            ? new HttpRequestMessage(HttpMethod.Get, replayUrl)
            : null;
}
